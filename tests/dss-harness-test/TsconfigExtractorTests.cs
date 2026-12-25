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
    /// the tree none; its path mappings are held as it writes them, with its baseUrl, each place tried as an import of code
    /// is - the link's to read (<see cref="PathMappings"/>), and no address root.
    /// </summary>
    [Fact]
    public void AProject_ReferencesWhatItsReferencesName_AndHoldsItsPathMappings()
    {
        var extract = Read("tsconfig.json", Root);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("tsconfig.json", "tsconfig.json"), (node.Name, node.Signature));
        Assert.Equal(
            [("packages/shapes/tsconfig.json", 14), ("web/jsconfig.json", 15)],
            extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.Equal(
            new ExtractPathMappings("./", [new("@app/*", ["src/*", "./generated/*"]), new("@config", ["config/index.ts"]), new("*", ["types/*"]), new("@bad/*/x", ["bad/*/x"])]),
            extract.PathMappings);
        Assert.Empty(extract.AddressRoots);
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A project's path mappings are each pattern its <c>paths</c> writes, once, where it first writes it, with the places it
    /// writes last, as JavaScript keeps a key written twice - those that are text, each as it is written, and none where it
    /// writes no list - and the directory they are from its <c>baseUrl</c> as it is written, its own where it writes none. A
    /// project that writes no pattern has none.
    /// </summary>
    [Fact]
    public void APathMapping_IsHeldAsItIsWritten()
    {
        static string? Held(string options)
            => Read("app/tsconfig.json", $$"""{ "compilerOptions": {{options}} }""").PathMappings is { } mappings
                ? $"{mappings.From}: {string.Join(" | ", mappings.Patterns.Select(mapping => $"{mapping.Pattern} = {string.Join(", ", mapping.Places)}"))}"
                : null;

        Assert.Equal(
            ".: b = ./2.ts | a/* = src\\*, /x/* | c =  | d = ",
            Held("""{ "paths": { "b": ["1.ts"], "a/*": ["src\\*", 3, " ", null, "/x/*"], "b": ["./2.ts"], "c": "c.ts", "d": [] } }"""));
        Assert.Equal("lib/: @/* = *", Held("""{ "baseUrl": "lib/", "paths": { "@/*": ["*"] } }"""));
        Assert.Equal("/work/lib: @/* = *", Held("""{ "baseUrl": "/work/lib", "paths": { "@/*": ["*"] } }"""));
        Assert.Equal(".: @/* = *", Held("""{ "baseUrl": " ", "paths": { "@/*": ["*"] } }"""));
        Assert.All((string[])["{}", """{ "baseUrl": "lib" }""", """{ "paths": {} }""", """{ "paths": ["a"] }""", """{ "paths": null }"""], options => Assert.Null(Held(options)));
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
            Assert.Null(extract.PathMappings);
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
                ("file:web/main.ts", "file:web/config/index.ts", 3), ("file:web/main.ts", "file:web/data.mjs", 8), ("file:web/main.ts", "file:web/generated/api.ts", 2),
                ("file:web/main.ts", "file:web/settings/index.ts", 6), ("file:web/main.ts", "file:web/src/util.ts", 1),
                ("file:web/main.ts", "file:web/vendor/jquery/dist/jquery.js", 7),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
        EdgeAssert.Held(new CodeEdge("typescript:web/main.ts.go", "typescript:web/src/util.ts.util", CodeEdgeKinds.Calls, 5, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("typescript:web/main.ts.go", "typescript:web/generated/api.ts.api", CodeEdgeKinds.Calls, 5, CodeConfidences.Unique), linked);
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

    /// <summary>
    /// An import finds what the one pattern it picks gives, as TypeScript 5.9.3 reads a project's <c>paths</c>: a pattern with
    /// text after its <c>*</c>, one whose place has text after its <c>*</c> or none, and the catch-all every other name - a
    /// package's own file after what the mapping gives it, and none where another pattern was picked, whose file is not
    /// there. An import of a URL is mapped as any other, and one by a path from its own file is mapped by none.
    /// </summary>
    [Fact]
    public void AnImport_FindsWhatTheOnePatternItPicksGives()
    {
        var linked = NpmExtractorTests.Link(
            ("tsconfig.json", """{ "compilerOptions": { "paths": { "*": ["types/*", "packages/*/src"], "@acme/*/x": ["x/*"], "@gone/*": ["gone/*"], "@one/*": ["one.ts"], "@icons/*": ["icons/*.js"], "https://deno.invalid/*": ["kept/*"] } } }"""),
            ("types/react.d.ts", "export const react: number;"),
            ("types/local.ts", "export const local = 1;"),
            ("types/@gone/y.ts", "export const y = 1;"),
            ("packages/ui/package.json", """{ "name": "ui", "main": "main.ts" }"""),
            ("packages/ui/main.ts", "export const ui = 1;"),
            ("packages/ui/src/index.ts", "export const ui = 2;"),
            ("packages/kit/package.json", """{ "name": "kit", "main": "main.ts" }"""),
            ("packages/kit/main.ts", "export const kit = 1;"),
            ("x/a/b.ts", "export const b = 1;"),
            ("one.ts", "export const one = 1;"),
            ("icons/star.js", "export const star = 1;"),
            ("icons/star.ts", "export const star = 2;"),
            ("kept/mod.ts", "export const mod = 1;"),
            ("main.ts", """
                import { react } from 'react';
                import { ui } from 'ui';
                import { kit } from 'kit';
                import { b } from '@acme/a/b/x';
                import { y } from '@gone/y';
                import { one } from '@one/more';
                import { star } from '@icons/star';
                import { mod } from 'https://deno.invalid/mod.ts';
                import { local } from './local';
                """));

        Assert.Equal(
            [
                ("file:main.ts", "file:icons/star.js", 7), ("file:main.ts", "file:kept/mod.ts", 8), ("file:main.ts", "file:one.ts", 6), ("file:main.ts", "file:packages/kit/main.ts", 3),
                ("file:main.ts", "file:packages/ui/src/index.ts", 2), ("file:main.ts", "file:types/react.d.ts", 1), ("file:main.ts", "file:x/a/b.ts", 4),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// What code takes of a module it loads by a URL a project maps is the mapped file's, as of any other module: the import
    /// reaches the file, and the code that takes a name of it uses that name's declaration. Red where a URL loaded so is
    /// taken as no file's, and what is taken of it as nothing's.
    /// </summary>
    [Fact]
    public void WhatCodeTakesOfAMappedUrlItLoads_IsTheMappedFiles()
    {
        var linked = NpmExtractorTests.Link(
            ("tsconfig.json", """{ "compilerOptions": { "paths": { "https://deno.invalid/*": ["kept/*"] } } }"""),
            ("kept/mod.ts", "export function run(): void {}\nexport function other(): void {}\n"),
            ("main.ts", "export async function open(): Promise<void> {\n  const { run } = await import('https://deno.invalid/mod.ts');\n}\n"));

        Assert.Equal(
            [(CodeEdgeKinds.Imports, "file:main.ts", "file:kept/mod.ts", 2), (CodeEdgeKinds.Uses, "typescript:main.ts.open", "typescript:kept/mod.ts.run", 2)],
            linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Imports or CodeEdgeKinds.Uses)
                .Select(edge => (edge.Kind, edge.From, edge.To, edge.Line)).OrderBy(edge => edge.Kind, StringComparer.Ordinal));
    }

    /// <summary>
    /// A place a project writes as an absolute path, and each of an absolute <c>baseUrl</c>, is the machine's: the tree's file
    /// there where the tree stands, none of a tree standing elsewhere - never a directory below the configuration's - and the
    /// imports found by one are found again where the tree moves.
    /// </summary>
    [Fact]
    public void AnAbsoluteBaseUrl_AndAnAbsolutePlace_AreReadWhereTheTreeStands()
    {
        CodeGraphFile[] files =
        [
            NpmExtractorTests.Extracted("a/tsconfig.json", """{ "compilerOptions": { "baseUrl": "/one/lib", "paths": { "@x/*": ["*"] } } }"""),
            NpmExtractorTests.Extracted("a/use.ts", "import { x } from '@x/x';"),
            NpmExtractorTests.Extracted("b/tsconfig.json", """{ "compilerOptions": { "baseUrl": "src", "paths": { "@x/*": ["/two/lib/*", "./*"] } } }"""),
            NpmExtractorTests.Extracted("b/use.ts", "import { x } from '@x/x';"),
            NpmExtractorTests.Extracted("b/src/x.ts", "export const x = 2;"),
            NpmExtractorTests.Extracted("a/one/lib/x.ts", "export const x = 3;"),
            NpmExtractorTests.Extracted("lib/x.ts", "export const x = 1;"),
        ];

        static string[] Found(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => $"{edge.From} {edge.To}")];

        var one = CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal));
        var two = CodeGraphLinker.Relink(one, files, new CodeGraphTreeRoot("/two", () => StringComparer.Ordinal));

        Assert.Equal(["file:a/use.ts file:lib/x.ts", "file:b/use.ts file:b/src/x.ts"], Found(one));
        Assert.Equal(["file:b/use.ts file:lib/x.ts"], Found(two));
        Assert.Equal(Found(CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/two", () => StringComparer.Ordinal))), Found(two));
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
    /// A project imports each configuration it extends as TypeScript finds it - by its path, its extension the file's where
    /// it writes none, by its package's name alone as what the package gives TypeScript's lookup, or by a name under it as
    /// what its exports give the name, or a file there - and each it references that is named otherwise, one that is a project's an edge to that project
    /// alone.
    /// </summary>
    [Fact]
    public void AProject_ImportsWhatItExtends_AndWhatItReferencesThatIsNoProject()
    {
        Assert.Equal(["1: ../base.json"], ProjectExtracts.Imports(Read("app/tsconfig.json", """{ "extends": "../base.json" }""").Imports));
        Assert.Equal(
            [
                "3: ../base | ../base.json",
                "4: address tsconfig:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json.json | tsconfig-nested:@acme/config/strict.json/package.json by configuration | tsconfig-index:@acme/config/strict.json | tsconfig-file:@acme/config/strict.json/tsconfig.json",
                "5: address tsconfig:base",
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
    /// A reference names the file where its path ends <c>.json</c> after more than that, its case as written, else its
    /// directory's <c>tsconfig.json</c>; an absolute one the machine's, its separators forward ones; and none from a disk's
    /// own directory, or above the tree.
    /// </summary>
    [Fact]
    public void AReference_NamesAsTypeScriptMakesIt_AnAbsoluteOneTheMachines()
    {
        var extract = Read("app/tsconfig.json", """
            { "references": [{ "path": "b/c.json" }, { "path": "b/C.JSON" }, { "path": ".json" }, { "path": "/w/x" }, { "path": "C:\\w\\y.json" }, { "path": "\\w\\z\\" }, { "path": "C:x" }, { "path": "../../out" }] }
            """);

        Assert.Equal(
            ["app/b/c.json", "app/b/C.JSON/tsconfig.json", "app/.json/tsconfig.json", "/w/x/tsconfig.json", "C:/w/y.json", "/w/z/tsconfig.json"],
            extract.References.Select(reference => reference.Name));
    }

    /// <summary>
    /// Linked, a project references the project of the tree's file an absolute path names, read where the tree stands, and
    /// none the tree's root does not begin.
    /// </summary>
    [Fact]
    public void Linked_AProjectReferencedByAnAbsolutePath_IsTheTreesProjectThere()
    {
        var linked = NpmExtractorTests.Link(
            ("app/tsconfig.json", "{ \"references\": [\n{ \"path\": \"/tree/lib/./a\" },\n{ \"path\": \"/elsewhere/lib/a\" }] }"),
            ("lib/a/tsconfig.json", "{}"));

        Assert.Equal(
            [("tsconfig:app/tsconfig.json", "tsconfig:lib/a/tsconfig.json", 2)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.ProjectReference).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A link made again of a tree standing elsewhere finds again the project an absolute path references, though no file
    /// changed: what the tree's root reached before reaches nothing now, and what it reached nothing for, the project there.
    /// </summary>
    [Fact]
    public void Linked_AProjectReferencedByAnAbsolutePath_IsFoundAgainWhereTheTreeStandsElsewhere()
    {
        var extractor = new TsconfigExtractor();
        CodeGraphFile[] files =
        [
            .. new[] { ("app/tsconfig.json", "{ \"references\": [\n{ \"path\": \"/one/lib\" },\n{ \"path\": \"/two/lib\" }] }"), ("lib/tsconfig.json", "{}") }
                .Select(file => new CodeGraphFile(file.Item1, extractor.Language, extractor.Extract(new CodeFileInput(file.Item1, file.Item2)))),
        ];
        var one = CodeGraphLinker.Link(files, new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal));
        var moved = CodeGraphLinker.Relink(one, files, new CodeGraphTreeRoot("/two", () => StringComparer.Ordinal));

        static IEnumerable<(string, string, int)> References(CodeGraphLinked linked)
            => linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.ProjectReference).Select(edge => (edge.From, edge.To, edge.Line));

        Assert.Equal([("tsconfig:app/tsconfig.json", "tsconfig:lib/tsconfig.json", 2)], References(one));
        Assert.Equal([("tsconfig:app/tsconfig.json", "tsconfig:lib/tsconfig.json", 3)], References(moved));
    }

    /// <summary>
    /// Linked, a project imports the configuration it extends where the tree holds it: the first of those its path is
    /// tried as, the one a package of the tree holds, and the configuration of the directory <c>..</c> is.
    /// </summary>
    [Fact]
    public void Linked_AProjectImportsTheConfigurationItExtends()
    {
        var linked = NpmExtractorTests.Link(
            ("app/tsconfig.json", "{ \"extends\": [\n\"../base\",\n\"@acme/config/strict\",\n\"@acme/config\",\n\"@outside/config\",\n\"..\"] }"),
            ("base.json", "{}"),
            ("tsconfig.json", "{}"),
            ("config/package.json", """{ "name": "@acme/config" }"""),
            ("config/strict.json", "{}"),
            ("config/tsconfig.json", "{}"));

        Assert.Equal(
            [("file:app/tsconfig.json", "file:base.json", 2), ("file:app/tsconfig.json", "file:config/strict.json", 3), ("file:app/tsconfig.json", "file:config/tsconfig.json", 4), ("file:app/tsconfig.json", "file:tsconfig.json", 6)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
        Assert.DoesNotContain(CodeGraphLimit.OutsideImport, linked.Signs.Values.SelectMany(signs => signs));
    }

    /// <summary>
    /// Linked, a project that extends a package by its name alone reaches what TypeScript takes of it, never the package's
    /// entry: its <c>tsconfig.json</c> beside a <c>main</c>, the file its <c>tsconfig</c> field names before its own
    /// <c>tsconfig.json</c>, what its <c>exports</c> give <c>.</c> before either, and nothing where its <c>exports</c> give
    /// no <c>.</c>, whatever else it holds.
    /// </summary>
    [Fact]
    public void Linked_AProjectExtendingAPackageByItsName_ReachesWhatTypeScriptTakes_NeverThePackagesEntry()
    {
        var linked = NpmExtractorTests.Link(
            ("app/tsconfig.json", "{ \"extends\": [\n\"@acme/main\",\n\"@acme/field\",\n\"@acme/exported\",\n\"@acme/subpaths\"] }"),
            ("main/package.json", """{ "name": "@acme/main", "main": "index.js" }"""),
            ("main/index.js", string.Empty),
            ("main/tsconfig.json", "{}"),
            ("field/package.json", """{ "name": "@acme/field", "tsconfig": "./configs/base.json" }"""),
            ("field/configs/base.json", "{}"),
            ("field/tsconfig.json", "{}"),
            ("exported/package.json", """{ "name": "@acme/exported", "exports": { ".": "./base.json" }, "tsconfig": "./tsconfig.json" }"""),
            ("exported/base.json", "{}"),
            ("exported/tsconfig.json", "{}"),
            ("subpaths/package.json", """{ "name": "@acme/subpaths", "exports": { "./strict": "./strict.json" } }"""),
            ("subpaths/strict.json", "{}"),
            ("subpaths/tsconfig.json", "{}"));

        Assert.Equal(
            [("file:app/tsconfig.json", "file:main/tsconfig.json", 2), ("file:app/tsconfig.json", "file:field/configs/base.json", 3), ("file:app/tsconfig.json", "file:exported/base.json", 4)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// Linked, a project that extends a directory - <c>..</c>, or a name under a package that has no <c>exports</c> - reaches the
    /// file the <c>tsconfig</c> field of that directory's <c>package.json</c> names before its <c>tsconfig.json</c>, as TypeScript
    /// takes one, and the latter where that file is none of the tree's or there is no field; a file of the name comes before
    /// either, and of a package that has <c>exports</c> neither is. Red where the directory's manifest is not read.
    /// </summary>
    [Fact]
    public void Linked_AProjectExtendingADirectory_ReachesWhatItsPackagesFieldNames_ThenItsOwn()
    {
        static string[] Reached(string extends, params (string Path, string Text)[] held)
            => [.. NpmExtractorTests.Link([("app/tsconfig.json", $$"""{ "extends": "{{extends}}" }"""), .. held]).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").Select(edge => edge.To)];

        const string Field = """{ "tsconfig": "./configs/base", "main": "./main.json" }""";
        (string, string)[] above = [("package.json", Field), ("tsconfig.json", "{}"), ("main.json", "{}")];

        Assert.Equal(["file:configs/base.json"], Reached("..", [.. above, ("configs/base.json", "{}")]));
        Assert.Equal(["file:tsconfig.json"], Reached("..", above));
        Assert.Equal(["file:tsconfig.json"], Reached("..", ("package.json", "{}"), ("tsconfig.json", "{}")));

        (string, string)[] under = [("cfg/strict/package.json", Field), ("cfg/strict/configs/base.json", "{}"), ("cfg/strict/tsconfig.json", "{}")];
        var bare = ("cfg/package.json", """{ "name": "@acme/cfg" }""");

        Assert.Equal(["file:cfg/strict/configs/base.json"], Reached("@acme/cfg/strict", [bare, .. under]));
        Assert.Equal(["file:cfg/strict.json"], Reached("@acme/cfg/strict", [bare, .. under, ("cfg/strict.json", "{}")]));
        Assert.Empty(Reached("@acme/cfg/strict", [("cfg/package.json", """{ "name": "@acme/cfg", "exports": { "./other": "./other.json" } }"""), .. under]));
    }

    /// <summary>
    /// Linked, a project that extends a package with <c>typesVersions</c> and no <c>exports</c> reaches what they map it to - a name
    /// under it, its name alone, and its directory by <c>..</c> - before the file of the package by its path, which a name no
    /// pattern's file answers is found as. Red where the configuration of another version's compiler is reached.
    /// </summary>
    [Fact]
    public void Linked_AProjectExtendingAPackageWithTypesVersions_ReachesWhatTheyMapItTo()
    {
        static string[] Reached(string project, string extends, params string[] held)
            => [.. NpmExtractorTests.Link(
                [
                    ("cfg/package.json", """{ "name": "@acme/cfg", "typesVersions": { "<5": { "*": ["v4/*"] }, "*": { "*": ["v5/*"], "by/*/name": ["v5/names/*.json"] } } }"""),
                    (project, $$"""{ "extends": "{{extends}}" }"""),
                    .. held.Select(file => (file, "{}")),
                ]).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == $"file:{project}").Select(edge => edge.To)];

        string[] held = ["cfg/strict.json", "cfg/v4/strict.json", "cfg/v5/strict.json", "cfg/tsconfig.json", "cfg/v5/tsconfig.json", "cfg/v5/names/a.json", "cfg/plain.json"];

        Assert.Equal(["file:cfg/v5/strict.json"], Reached("app/tsconfig.json", "@acme/cfg/strict", held));
        Assert.Equal(["file:cfg/v5/strict.json"], Reached("app/tsconfig.json", "@acme/cfg/strict.json", held));
        Assert.Equal(["file:cfg/v5/names/a.json"], Reached("app/tsconfig.json", "@acme/cfg/by/a/name", held));
        Assert.Equal(["file:cfg/v5/tsconfig.json"], Reached("app/tsconfig.json", "@acme/cfg", held));
        Assert.Equal(["file:cfg/v5/tsconfig.json"], Reached("cfg/app/tsconfig.json", "..", held));
        Assert.Equal(["file:cfg/plain.json"], Reached("app/tsconfig.json", "@acme/cfg/plain", held));
    }

    /// <summary>
    /// Linked, a name under a package with <c>typesVersions</c> whose directory holds a <c>package.json</c> of its own is never
    /// asked of them, as TypeScript looks for that one first: it is the file of its name where there is one, else what that
    /// directory's own gives - and nothing where that gives none - and is mapped again once the nested <c>package.json</c> is
    /// gone. A package that writes an <c>exports</c> that says nothing is asked all the same. Each link made again is the whole
    /// link of its tree. Red where the configuration the root's mapping names is imported in the stead of the one TypeScript loads.
    /// </summary>
    [Fact]
    public void Linked_ANameWhoseDirectoryHoldsAPackageOfItsOwn_IsThatOnes_NeverMappedByItsPackagesTypesVersions()
    {
        const string Nested = "cfg/strict/package.json", Versions = """ "typesVersions": { "*": { "*": ["v5/*"] } } """;

        static CodeGraphFile[] Tree(string package, params (string Path, string Text)[] files)
        {
            (string Path, string Text)[] held = [("cfg/package.json", package), ("cfg/v5/strict.json", "{}"), ("app/tsconfig.json", """{ "extends": "@acme/cfg/strict" }"""), .. files];
            return [.. held.Select(file => NpmExtractorTests.Extracted(file.Path, file.Text))];
        }

        static string[] Reached(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").Select(edge => edge.To)];

        var mapped = $$"""{ "name": "@acme/cfg", {{Versions}} }""";
        (string, string) nested = (Nested, """{ "tsconfig": "base.json" }"""), own = ("cfg/strict/base.json", "{}"), beside = ("cfg/strict.json", "{}");

        Assert.Equal(["file:cfg/strict/base.json"], Reached(CodeGraphLinker.Link(Tree(mapped, nested, own), TreeRoots.Any)));
        Assert.Equal(["file:cfg/strict.json"], Reached(CodeGraphLinker.Link(Tree(mapped, nested, own, beside), TreeRoots.Any)));
        Assert.Empty(Reached(CodeGraphLinker.Link(Tree(mapped, nested), TreeRoots.Any)));
        Assert.Equal(["file:cfg/v5/strict.json"], Reached(CodeGraphLinker.Link(Tree($$"""{ "name": "@acme/cfg", "exports": null, {{Versions}} }""", nested, own), TreeRoots.Any)));

        var without = Tree(mapped, own);
        var with = Tree(mapped, own, nested);
        var first = CodeGraphLinker.Link(without, TreeRoots.Any);
        var come = CodeGraphLinker.RelinkChange(first, [NpmExtractorTests.Extracted(nested.Item1, nested.Item2)], [], TreeRoots.Any);
        var gone = CodeGraphLinker.RelinkChange(come, [], [Nested], TreeRoots.Any);

        Assert.Equal(["file:cfg/v5/strict.json"], Reached(first));
        Assert.Equal(["file:cfg/strict/base.json"], Reached(come));
        Assert.Equal(CodeGraphLinker.Link(with, TreeRoots.Any).Edges, come.Edges);
        Assert.Equal(["file:cfg/v5/strict.json"], Reached(gone));
        Assert.Equal(first.Edges, gone.Edges);
    }

    /// <summary>
    /// Linked, the directory a name under a package with no <c>exports</c> that are truthy names, where no file of its name answers,
    /// is asked of the package's <c>typesVersions</c> for its index, each place from that directory, before its
    /// <c>tsconfig.json</c>, as TypeScript asks them with the package's own <c>package.json</c> - but where the package writes no
    /// <c>exports</c> and the directory holds a <c>package.json</c> of its own, which answers alone, by its <c>tsconfig</c>
    /// field and then that directory's <c>tsconfig.json</c>; and never that one where the package writes an <c>exports</c> that
    /// says nothing. A nested <c>package.json</c> come and gone links as the whole tree does. Red where the index is never asked
    /// of the mappings, where it is asked of them in the nested one's stead, and where the nested one is read whatever the
    /// package writes.
    /// </summary>
    [Fact]
    public void Linked_ADirectoryANameUnderAPackageNames_IsAskedOfItsTypesVersionsForItsIndex_UnlessItsOwnPackageAnswers()
    {
        const string Versions = """ "typesVersions": { "*": { "tsconfig": ["types/tsconfig.json"] } } """, Nested = "cfg/strict/package.json";
        var none = $$"""{ "name": "@acme/cfg", {{Versions}} }""";
        var falsy = $$"""{ "name": "@acme/cfg", "exports": false, {{Versions}} }""";
        (string, string) mapped = ("cfg/strict/types/tsconfig.json", "{}"), index = ("cfg/strict/tsconfig.json", "{}"), field = (Nested, """{ "tsconfig": "base.json" }"""),
            bare = (Nested, "{}"), own = ("cfg/strict/base.json", "{}");

        static CodeGraphFile[] Tree(string package, params (string Path, string Text)[] files)
        {
            (string Path, string Text)[] held = [("cfg/package.json", package), ("app/tsconfig.json", """{ "extends": "@acme/cfg/strict" }"""), .. files];
            return [.. held.Select(file => NpmExtractorTests.Extracted(file.Path, file.Text))];
        }

        static string[] Reached(CodeGraphLinked linked) => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").Select(edge => edge.To)];

        string[] Linked(string package, params (string Path, string Text)[] files) => Reached(CodeGraphLinker.Link(Tree(package, files), TreeRoots.Any));

        Assert.Equal(["file:cfg/strict/types/tsconfig.json"], Linked(none, mapped, index));
        Assert.Equal(["file:cfg/strict/tsconfig.json"], Linked(none, index));
        Assert.Equal(["file:cfg/strict/base.json"], Linked(none, mapped, index, field, own));
        Assert.Equal(["file:cfg/strict/tsconfig.json"], Linked(none, mapped, index, bare));
        Assert.Equal(["file:cfg/strict/types/tsconfig.json"], Linked(falsy, mapped, index, field, own));

        var first = CodeGraphLinker.Link(Tree(none, mapped, index, own), TreeRoots.Any);
        var come = CodeGraphLinker.RelinkChange(first, [NpmExtractorTests.Extracted(field.Item1, field.Item2)], [], TreeRoots.Any);
        var gone = CodeGraphLinker.RelinkChange(come, [], [Nested], TreeRoots.Any);

        Assert.Equal(["file:cfg/strict/types/tsconfig.json"], Reached(first));
        Assert.Equal(CodeGraphLinker.Link(Tree(none, mapped, index, own, field), TreeRoots.Any).Edges, come.Edges);
        Assert.Equal(first.Edges, gone.Edges);
    }

    /// <summary>
    /// Linked, each place a package's <c>typesVersions</c> map a name under it to is tried as TypeScript's loader of that lookup
    /// tries it (TypeScript 5.9.3, <c>moduleNameResolver.ts</c>, <c>loadModuleFromSpecificNodeModulesDirectory</c>): as a file
    /// first, then as a directory with the package's own <c>package.json</c> - by what the same <c>typesVersions</c> map
    /// <c>tsconfig</c> to from that place (<c>loadNodeModuleFromDirectoryWorker</c>), then by its <c>tsconfig.json</c>; a place of
    /// that second asking is tried as a file and by its own <c>tsconfig.json</c>, never asking them again. Red where a mapped place
    /// is never asked of them for its index, where that asking comes before the place as a file, and where a place of it asks
    /// them again.
    /// </summary>
    [Fact]
    public void Linked_EachPlaceAPackageMapsANameUnderItTo_IsAskedOfItsTypesVersionsForItsIndex_AsADirectory()
    {
        var package = """{ "name": "@acme/cfg", "typesVersions": { "*": { "strict": ["presets/strict"], "tsconfig": ["types/tsconfig.json"] } } }""";
        var again = """{ "name": "@acme/cfg", "typesVersions": { "*": { "strict": ["presets/strict"], "tsconfig": ["types"] } } }""";
        (string, string) mapped = ("cfg/presets/strict/types/tsconfig.json", "{}"), index = ("cfg/presets/strict/tsconfig.json", "{}"), file = ("cfg/presets/strict.json", "{}"),
            inner = ("cfg/presets/strict/types/tsconfig.json", "{}"), twice = ("cfg/presets/strict/types/types/tsconfig.json", "{}");

        string[] Linked(string manifest, params (string Path, string Text)[] files)
        {
            (string Path, string Text)[] held = [("cfg/package.json", manifest), ("app/tsconfig.json", """{ "extends": "@acme/cfg/strict" }"""), .. files];
            var linked = CodeGraphLinker.Link([.. held.Select(one => NpmExtractorTests.Extracted(one.Path, one.Text))], TreeRoots.Any);
            return [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").Select(edge => edge.To)];
        }

        Assert.Equal(["file:cfg/presets/strict/types/tsconfig.json"], Linked(package, mapped, index));
        Assert.Equal(["file:cfg/presets/strict/tsconfig.json"], Linked(package, index));
        Assert.Equal(["file:cfg/presets/strict.json"], Linked(package, mapped, index, file));

        // The place "types" from the mapped one is a directory tried by its own tsconfig.json, its mappings not asked again.
        Assert.Equal(["file:cfg/presets/strict/types/tsconfig.json"], Linked(again, inner, twice, index));
    }

    /// <summary>
    /// Linked, a place a package's <c>typesVersions</c> map a name under it to that is the package's own directory - and the
    /// directory a name under it names, where that is the package's own - is tried with the package's <c>tsconfig</c> field, as
    /// its directory is (TypeScript 5.9.3, <c>moduleNameResolver.ts</c>, <c>loadNodeModuleFromDirectoryWorker</c>: the field is
    /// read only where what it tries is the package's directory, and its <c>typesVersions</c> asked for the field's file): what
    /// they map that file to, then the file, then its <c>tsconfig.json</c>. A place under the package is never tried by a
    /// <c>package.json</c> of its own (the loader asks none again, <c>considerPackageJson</c> false). Red where the package's
    /// directory, as a place or a name's, is asked of them for its index in place of its field.
    /// </summary>
    [Fact]
    public void Linked_APlaceThatIsThePackagesOwnDirectory_IsTriedWithItsTsconfigField_AndNoOtherPlaceByAPackageJsonOfItsOwn()
    {
        const string Versions = "\"typesVersions\": { \"*\": { \"strict\": [\".\"], \"loose\": [\"presets/loose\"], \"base.json\": [\"presets/base.json\"] } }";
        var package = $$"""{ "name": "@acme/cfg", "tsconfig": "./base.json", {{Versions}} }""";
        var closed = $$"""{ "name": "@acme/cfg", "exports": false, "tsconfig": "./base.json", {{Versions}} }""";
        (string, string) mapped = ("cfg/presets/base.json", "{}"), field = ("cfg/base.json", "{}"), index = ("cfg/tsconfig.json", "{}"),
            nested = ("cfg/presets/loose/package.json", """{ "tsconfig": "./x.json" }"""), named = ("cfg/presets/loose/x.json", "{}"), loose = ("cfg/presets/loose/tsconfig.json", "{}");

        string[] Linked(string manifest, string extends, params (string Path, string Text)[] files)
        {
            (string Path, string Text)[] held = [("cfg/package.json", manifest), ("app/tsconfig.json", $$"""{ "extends": "{{extends}}" }"""), .. files];
            var linked = CodeGraphLinker.Link([.. held.Select(one => NpmExtractorTests.Extracted(one.Path, one.Text))], TreeRoots.Any);
            return [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").Select(edge => edge.To)];
        }

        Assert.Equal(["file:cfg/presets/base.json"], Linked(package, "@acme/cfg/strict", mapped, field, index));
        Assert.Equal(["file:cfg/base.json"], Linked(package, "@acme/cfg/strict", field, index));
        Assert.Equal(["file:cfg/tsconfig.json"], Linked(package, "@acme/cfg/strict", index));
        Assert.Equal(["file:cfg/presets/base.json"], Linked(closed, "@acme/cfg/.", mapped, field, index));
        Assert.Equal(["file:cfg/base.json"], Linked(closed, "@acme/cfg/.", field, index));

        // A place under the package is a directory tried by its own tsconfig.json alone, whatever a package.json there says.
        Assert.Equal(["file:cfg/presets/loose/tsconfig.json"], Linked(package, "@acme/cfg/loose", nested, named, loose));
    }

    /// <summary>
    /// Linked, a project that extends a name under a package reaches what TypeScript takes for it: where the package has
    /// <c>exports</c>, what the key that writes the name gives it under the conditions TypeScript's lookup takes, else what
    /// a directory's key or a key with a <c>*</c> gives - one that ends it, one with more after it, one that follows no
    /// <c>/</c>, whose target holds it anywhere and however often - with <c>.json</c> in place of a <c>.ts</c> end, and nothing
    /// where they give none - no file of the package by its path; where it has none, the file of its directory.
    /// </summary>
    [Fact]
    public void Linked_AProjectExtendingANameUnderAPackage_ReachesWhatItsExportsGiveIt()
    {
        var linked = NpmExtractorTests.Link(
            ("app/tsconfig.json", "{ \"extends\": [\n\"@acme/cfg/strict\",\n\"@acme/cfg/presets/node.json\",\n\"@acme/cfg/lib/base.ts\",\n\"@acme/cfg/import-only\",\n\"@acme/cfg/missing.json\",\n\"@acme/plain/x.ts\",\n"
                + "\"@acme/keys/strict.json\",\n\"@acme/keys/base\",\n\"@acme/keys/pre-node\",\n\"@acme/keys/web/app.js\"] }"),
            ("cfg/package.json", """{ "name": "@acme/cfg", "exports": { "./strict": { "import": "./esm/strict.json", "require": "./strict.json" }, "./presets/*": "./configs/*", "./lib/": "./src/lib/", "./import-only": { "import": "./import-only.json" } } }"""),
            ("cfg/strict.json", "{}"),
            ("cfg/esm/strict.json", "{}"),
            ("cfg/configs/node.json", "{}"),
            ("cfg/src/lib/base.json", "{}"),
            ("cfg/src/lib/base.ts", string.Empty),
            ("cfg/import-only.json", "{}"),
            ("cfg/missing.json", "{}"),
            ("keys/package.json", """{ "name": "@acme/keys", "exports": { "./*.json": "./configs/*.json", "./*": "./*/tsconfig.json", "./pre-*": "./presets/tsconfig.*.json", "./web/*.js": "./web/*/*.js" } }"""),
            ("keys/configs/strict.json", "{}"),
            ("keys/base/tsconfig.json", "{}"),
            ("keys/presets/tsconfig.node.json", "{}"),
            ("keys/web/app/app.json", "{}"),
            ("plain/package.json", """{ "name": "@acme/plain" }"""),
            ("plain/x.json", "{}"),
            ("plain/x.ts", string.Empty));

        Assert.Equal(
            [
                ("file:app/tsconfig.json", "file:cfg/strict.json", 2), ("file:app/tsconfig.json", "file:cfg/configs/node.json", 3), ("file:app/tsconfig.json", "file:cfg/src/lib/base.json", 4),
                ("file:app/tsconfig.json", "file:plain/x.json", 7), ("file:app/tsconfig.json", "file:keys/configs/strict.json", 8), ("file:app/tsconfig.json", "file:keys/base/tsconfig.json", 9),
                ("file:app/tsconfig.json", "file:keys/presets/tsconfig.node.json", 10), ("file:app/tsconfig.json", "file:keys/web/app/app.json", 11),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// Linked, a project that extends a name of its package's own reaches what the <c>imports</c> of the nearest <c>package.json</c>
    /// over it give as TypeScript's lookup of a configuration takes it: each condition's file a candidate; a file of the package
    /// where it ends <c>.json</c>, or with <c>.json</c> in place of a <c>.ts</c>, and none of a target with no extension; a package's
    /// name as a project that extends it by that name finds it - its <c>tsconfig.json</c>, never its entry, and never what the
    /// project's own <c>paths</c> map the name to; and nothing where they give none - while code that imports the name beside it
    /// takes the file as code does. Red where a target is tried as code tries a path or looked up as code looks a package up, and
    /// where the two lookups keep one answer.
    /// </summary>
    [Fact]
    public void Linked_AProjectExtendingANameOfItsPackagesOwn_ReachesWhatItsImportsGiveAsTypeScriptTakesIt()
    {
        var linked = NpmExtractorTests.Link(
            ("package.json", """{ "name": "app", "imports": { "#base": { "import": "./esm/base.json", "require": "./configs/base.json" }, "#strict": "./configs/strict.ts", "#plain": "./configs/plain", "#shared": "@acme/cfg", "#shared-strict": "@acme/cfg/strict" } }"""),
            ("app/tsconfig.json", "{ \"compilerOptions\": { \"paths\": { \"@acme/cfg\": [\"../other/tsconfig.json\"] } }, \"extends\": [\n\"#base\",\n\"#strict\",\n\"#plain\",\n\"#shared\",\n\"#shared-strict\",\n\"#none\"] }"),
            ("esm/base.json", "{}"),
            ("configs/base.json", "{}"),
            ("configs/strict.ts", string.Empty),
            ("configs/strict.json", "{}"),
            ("configs/plain.js", string.Empty),
            ("configs/plain.json", "{}"),
            ("cfg/package.json", """{ "name": "@acme/cfg", "main": "index.js" }"""),
            ("cfg/index.js", string.Empty),
            ("cfg/tsconfig.json", "{}"),
            ("cfg/strict.json", "{}"),
            ("other/tsconfig.json", "{}"),
            ("tools/run.js", "import a from '#strict';"));

        Assert.Equal(["file:configs/strict.ts"], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:tools/run.js").Select(edge => edge.To));
        Assert.Equal(
            [
                ("file:app/tsconfig.json", "file:configs/base.json", 2), ("file:app/tsconfig.json", "file:esm/base.json", 2), ("file:app/tsconfig.json", "file:configs/strict.json", 3),
                ("file:app/tsconfig.json", "file:cfg/tsconfig.json", 5), ("file:app/tsconfig.json", "file:cfg/strict.json", 6),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/tsconfig.json").OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    private static FileExtract Read(string path, string text) => new TsconfigExtractor().Extract(new CodeFileInput(path, text));
}
