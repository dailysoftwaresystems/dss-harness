using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.NodeLookup;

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
    /// What the help says of a package's entry names each field the extractor reads for it, in the order it tries them, from
    /// the one list it reads by (<c>NpmExtractor.Entries</c>, <c>NpmExtractor.Typings</c>): its reading, the fields of one
    /// that begins with a / and those TypeScript alone reads, what its directory is loaded as by code, and the limit of which
    /// field gives its name. Red where a sentence names a field otherwise than the list.
    /// </summary>
    [Fact]
    public void TheHelp_NamesEachEntryFieldTheExtractorReads_AsItsOneListHoldsThem()
    {
        var help = new NpmExtractor().Help;

        Assert.Contains("its entry (its exports' ., source, module, main, types, typings, else an index file,", help.Reads, StringComparison.Ordinal);
        Assert.Contains("a source, module or main that begins with a / is read from its directory, as a bundler reads it, and types and typings, which TypeScript alone reads,", help.Reads, StringComparison.Ordinal);
        Assert.Contains("(to code its source, module, main, types and typings, to a tool", help.Reads, StringComparison.Ordinal);
        Assert.Equal(
            "which conditions (import, require, node, browser, types and the rest) of what its exports and its imports give a run takes, and which of its entry fields (source, module, main, types, typings) gives its name where its exports give none of its files: every file they may give that the repository holds is a candidate, each of a list's among them, which a run tries in turn",
            Assert.Single(help.DoesNotSee, limit => limit.Name == "export-conditions").Says);
    }

    /// <summary>
    /// A package is a project named by its name, its header the line that names it and its summary its description's first
    /// sentence; each package it depends on - in its dependencies, its dev, peer and optional ones - is a reference to that
    /// package by its name; its address roots are its entry - its exports' . conditions in the order written, then its
    /// source, module, main, types and typings, then its directory's index and its source's, each the file as it is written, tried
    /// as the importing file's language tries a path, and one its exports give one of several its name may be - and one of every key its exports write for the names under it, each target as it is written and a
    /// blocked one's none, what a key gives tried as an import of code is; a package that names its exports has no root of its
    /// directory.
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
            [("src/index.ts", true, 0), ("dist/index.cjs", true, 0), .. Indexes.Select(index => (index, false, 0))],
            extract.AddressRoots.Where(root => root.Prefix == "@acme/shapes").Select(root => (root.Directory, root.Either, root.Group)));
        Assert.All(extract.AddressRoots.Where(root => root.Prefix == "@acme/shapes"), root => Assert.True(root is { Whole: true, AsCode: true }));
        Assert.Equal(
            [Exported("exports:@acme/shapes/", null, new("./geometry", ["./src/geometry.ts"]), new("./parts/*", ["./src/parts/*"]), new("./private/*", []))],
            extract.AddressRoots.Where(root => root.Prefix != "@acme/shapes" && !root.Prefix.StartsWith(ConfigExtends.TypeScriptLookup, StringComparison.Ordinal)));
        Assert.Null(extract.Problem("npm", CodeFileText.Lines(Shapes).Count));
        Assert.All(extract.AddressRoots, root => Assert.False(root.Local));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// An entry is what its exports give whatever shape they take - a string, an array of fallbacks, an object of
    /// conditions with no subpath, nested conditions, a subpath's array, none that begins otherwise than ./ - then its fields, each file once as it is written,
    /// what its exports give apart from its fields; and every key for a name under it as it is written, whatever its * and its targets' are, a key
    /// written twice its last value, its targets what its value gives under any condition, each once, that begin ./ with no
    /// ., .. or node_modules segment after it; and no key where one begins otherwise than ., which is a condition. One with no
    /// exports has its directory's files under its name, and, for a configuration that extends one, under TypeScript's lookup.
    /// </summary>
    [Fact]
    public void AnEntry_IsWhatItsExportsGive_ThenItsFields_EachFileOnce()
    {
        string[] Whole(string text)
            => [.. Read("package.json", text).AddressRoots.Where(root => root.Whole && root.Prefix == "p").Select(root => root.Directory).Where(directory => !Indexes.Contains(directory, StringComparer.Ordinal))];

        Assert.Equal(
            ["x.js", "x.js", "lib/main.js"],
            Whole("""{ "name": "p", "exports": "./x.js", "main": "lib/main.js", "module": "./x.js" }"""));
        var once = Read("package.json", """{ "name": "p", "exports": "./x.js", "module": "./x.js", "main": "x.js" }""").AddressRoots;
        Assert.Equal(once.Distinct(), once);
        Assert.Equal([("x.js", true, 0), ("x.js", true, 1), .. Indexes.Select(index => (index, false, 0))], once.Where(root => root.Prefix == "p").Select(root => (root.Directory, root.Either, root.Group)));
        Assert.Equal(["e.mjs", "f.json"], Whole("""{ "name": "p", "exports": ["./e.mjs", "./f.json"] }"""));
        Assert.Equal(
            ["esm/index.js", "types/index.d.ts", "cjs/index.js"],
            Whole("""{ "name": "p", "exports": { "node": { "import": "./esm/index.js", "types": "./types/index.d.ts" }, "default": "./cjs/index.js" } }"""));
        Assert.Equal(["a.js", "b.css"], Whole("""{ "name": "p", "exports": { ".": ["./a.js", { "default": "./b.css" }] } }"""));
        Assert.Empty(Whole("""{ "name": "p", "exports": ["/x.js", "x.js", "../x.js", "./a/../x.js"] }"""));
        Assert.Equal(["src/p.ts", "m.js", "t.d.ts"], Whole("""{ "name": "p", "source": "src/p.ts", "module": "m.js", "main": "", "typings": "t.d.ts" }"""));

        static ExtractAddressRoot[] Under(string text) => [.. Read("package.json", text).AddressRoots.Where(root => root.Prefix != "p" && !root.Prefix.StartsWith(ConfigExtends.TypeScriptLookup, StringComparison.Ordinal))];

        Assert.Equal(
            [
                Exported(
                    "exports:p/",
                    null,
                    new("./a/*/b", ["./a/*/b.js"]),
                    new("./c", ["./c.d.ts", "./c.mjs", "./c.js"]),
                    new("./d/*", ["./d.js"]),
                    new("./e/*.js", ["./e/*.js"]),
                    new("./f*", ["./src/f/*"]),
                    new("./dir/", ["./dist/"]),
                    new("./h", []),
                    new("./i", ["./i.js"]),
                    new("./twice", ["./second.js"])),
            ],
            Under("""
                { "name": "p", "exports": {
                  ".": "./m.js", "./a/*/b": "./a/*/b.js", "./c": ["./c.d.ts", { "import": "./c.mjs", "default": { "node": "./c.js", "default": "./c.mjs" } }],
                  "./d/*": "./d.js", "./e/*.js": "./e/*.js", "./f*": "./src/f/*", "./dir/": "./dist/", "./h": null,
                  "./i": ["i.js", "../i.js", "./a/../i.js", "./node_modules/i.js", "./i.js"], "./twice": "./first.js", "./twice": "./second.js"
                } }
                """));
        Assert.Empty(Under("""{ "name": "p", "exports": { ".": "./m.js" } }"""));
        Assert.Empty(Under("""{ "name": "p", "exports": { "./x": "./x.js", "import": "./y.js" } }"""));
        Assert.Empty(Under("""{ "name": "p", "exports": { "import": "./y.js" } }"""));
        Assert.Empty(Under("""{ "name": "p", "exports": ["./y.js"] }"""));
        Assert.Equal(
            [("p/", "."), ("tsconfig-file:p/", "."), ("tsconfig-nested:p/", ".")],
            Read("package.json", """{ "name": "p" }""").AddressRoots.Where(root => !root.Whole).Select(root => (root.Prefix, root.Directory)));
        Assert.Single(Read("package.json", """{ "name": "p", "exports": null }""").AddressRoots, root => root is { Prefix: "p/", Whole: false });
    }

    /// <summary>
    /// Which of a package's exports is its own entry is one answer for both that ask by the package's name alone, an import of code
    /// and a configuration that extends it: all of them where they are a string, a list or conditions alone, else what their .
    /// gives, its last where it is written twice, and none where a key begins . and none is it - a condition beside such a key
    /// is none. Red where either reads an entry the other does not.
    /// </summary>
    [Theory]
    [InlineData("""  "./e.json"  """, true)]
    [InlineData("""  ["./e.json"]  """, true)]
    [InlineData("""  { "require": "./e.json" }  """, true)]
    [InlineData("""  { "./b": "./b.json", ".": "./e.json" }  """, true)]
    [InlineData("""  { ".": "./no.json", "./b": "./b.json", ".": "./e.json" }  """, true)]
    [InlineData("""  { "./b": "./e.json" }  """, false)]
    [InlineData("""  { "./b": "./b.json", "require": "./e.json" }  """, false)]
    public void APackagesEntry_IsOneValueOfItsExports_ToCodeAndToAConfigurationThatExtendsIt(string exports, bool entry)
    {
        var roots = Read("package.json", $$"""{ "name": "p", "exports": {{exports}} }""").AddressRoots.Where(root => root.Whole).ToList();
        string[] expected = entry ? ["e.json"] : [];

        Assert.Equal(expected, roots.Where(root => root.Prefix == "p").Select(root => root.Directory).Except(Indexes));
        Assert.Equal(expected, roots.Where(root => root.Prefix == $"{ConfigExtends.TypeScriptLookup}p").Select(root => root.Directory));
    }

    /// <summary>
    /// A package says what its directory is loaded as by a path that names it, whatever it is called and whatever it exports: to
    /// code, each file its fields name - <c>source</c>, <c>module</c>, <c>main</c>, <c>types</c>, <c>typings</c> - as it is written,
    /// each once, for the importing file's language to try; to Node's <c>require.resolve</c>, its <c>main</c> with Node's endings after it; and to a TypeScript
    /// configuration, its <c>tsconfig</c> as TypeScript tries one - each the files from its own directory, one above it among
    /// them; none from a disk's root, none that is the directory itself but to code, whose order it keeps its place in, and
    /// nothing of a field that is no text, of a manifest that is no object or that is cut off. A source, module or main that
    /// begins with a / is, to code, one from the directory, as a bundler reads it, and the machine's to the others, as types and
    /// typings are to all; and a path blank once cleaned names nothing, the rest of the package read.
    /// </summary>
    [Fact]
    public void APackage_SaysWhatItsDirectoryIsLoadedAs_ToEachLookup()
    {
        static string[] Said(string text)
            => [.. (Read("p/package.json", text).DirectoryFiles ?? []).Select(given => $"{given.Lookup}: {string.Join(' ', given.Files)}")];

        Assert.Equal(
            ["code: lib/a.js t.d.ts", "main: lib/a.js lib/a.js.js lib/a.js.json lib/a.js/index.js lib/a.js/index.json"],
            Said("""{ "name": "p", "exports": "./x.js", "types": "t.d.ts", "main": "./lib/a.js", "module": "lib/a.js" }"""));
        Assert.Equal(["code: ../up.js", "main: ../up.js ../up.js.js ../up.js.json ../up.js/index.js ../up.js/index.json"], Said("""{ "main": "../up.js" }"""));
        Assert.Equal(["configuration: base.json base/tsconfig.json"], Said("""{ "tsconfig": "./base" }"""));
        Assert.Equal(["code: s.json", "main: s.json s.json.js s.json.json s.json/index.js s.json/index.json", "configuration: s.json s.json.json s.json/tsconfig.json"], Said("""{ "main": "s.json", "tsconfig": "s.json" }"""));

        var itself = Assert.Single(Read("p/package.json", """{ "main": ".", "tsconfig": "./" }""").DirectoryFiles!);
        Assert.Equal((CodeDirectoryLookups.Code, "."), (itself.Lookup, Assert.Single(itself.Files)));

        foreach (var field in new[] { "source", "module", "main" })
        {
            Assert.Equal(["code: lib/x.js"], Said($$"""{ "{{field}}": "/lib/x.js" }"""));
        }

        foreach (var none in new[] { "{}", """{ "name": "p" }""", """{ "types": "/t.d.ts", "typings": "\\t.d.ts", "main": "C:\\x.js", "module": "C:x.js", "tsconfig": "C:\\x.json" }""", """{ "tsconfig": "/x.json" }""", """{ "main": 1, "module": " ", "tsconfig": ["x"] }""", "[]", "{ \"main\": \"x.js\"" })
        {
            Assert.Null(Read("p/package.json", none).DirectoryFiles);
        }

        // Blank once cleaned: nothing is named, and the package is read none the less.
        var blank = Read("p/package.json", """{ "name": "p", "source": "./ ", "module": "/ ", "main": "./ ", "types": " /", "tsconfig": "./ " }""");
        Assert.Null(blank.DirectoryFiles);
        Assert.Equal(Indexes, blank.AddressRoots.Where(root => root.Prefix == "p").Select(root => root.Directory));
        Assert.Equal(["tsconfig.json"], blank.AddressRoots.Where(root => root.Prefix == $"{ConfigExtends.TypeScriptLookup}p").Select(root => root.Directory));
    }

    /// <summary>
    /// A package gives the names of its own its files import by what its <c>imports</c> write: each key that begins with a
    /// <c>#</c>, and names more, once, with what its value gives whatever condition each is of, in their order and each once - a
    /// target of the package's directory or a package's name, and no path out of it, URL, name Node keeps for itself or name of
    /// its own; a key that gets none with none; and none, rather than nothing said, where the manifest has no such keys or does
    /// not read, for it is the nearest of the files under it.
    /// </summary>
    [Fact]
    public void APackage_GivesTheNamesOfItsOwn_WhatItsImportsWrite()
    {
        static string[]? Given(string text)
            => Read("p/package.json", text).OwnNames is { } names ? [.. names.Select(name => $"{name.Key}: {string.Join(' ', name.Targets)}")] : null;

        Assert.Equal(
            ["#db: ./db.node.js @acme/db ./db.js", "#lib/*: ./src/*.js", "#/*: ./*", "#none: ", "#bad: ./ok.js", "#twice: ./second.js"],
            Given("""
                { "name": "p", "imports": {
                  "#db": { "node": { "import": "./db.node.js", "require": "@acme/db" }, "default": ["./db.js", "./db.node.js"] }, "#lib/*": "./src/*.js", "#/*": "./*", "#none": null,
                  "#bad": ["../up.js", "/abs.js", "C:/x.js", "https://example.com/x.js", "node:fs", "#db", "./a/../b.js", " ", "./ok.js"], "#twice": "./first.js", "#twice": "./second.js",
                  "#": "./no.js", "db": "./no.js", "./x": "./no.js"
                } }
                """)!);

        foreach (var none in new[] { "{}", """{ "imports": ["./x.js"] }""", """{ "imports": "./x.js" }""", "[]", "{ \"imports\": { \"#x\": \"./x.js\" }" })
        {
            Assert.Equal([], Given(none)!);
        }

        Assert.Null(NpmExtractorTests.Extracted("p/composer.json", "{}").Extract!.OwnNames);
    }

    /// <summary>
    /// A package gives TypeScript's own lookup of a configuration by its name one whole address
    /// (<see cref="ConfigExtends.TypeScriptLookup"/>), the files in the order TypeScript takes them, each as named: its
    /// <c>tsconfig.json</c> where it says nothing else; where it has a <c>tsconfig</c> field, the file that names - with
    /// <c>.json</c> after it and as a directory's <c>tsconfig.json</c>, and in place of no extension but those TypeScript
    /// changes - before it; and where its <c>exports</c> are truthy, what they give <c>.</c> alone, so none where they give
    /// no <c>.</c>, its field and its <c>tsconfig.json</c> passed over - <c>null</c>, <c>false</c>, <c>0</c> and <c>""</c>
    /// being none, as TypeScript takes them.
    /// </summary>
    [Fact]
    public void APackage_GivesTypeScriptsLookupOfItsName_WhatTypeScriptTakes_InItsOrder()
    {
        static string[] Lookup(string text)
        {
            var roots = Read("p/package.json", text).AddressRoots.Where(root => root.Prefix == $"{ConfigExtends.TypeScriptLookup}p").ToList();

            Assert.All(roots, root => Assert.Equal(("tsconfig:p", true, false), (root.Prefix, root.Whole, root.Local)));
            return [.. roots.Select(root => root.Directory)];
        }

        Assert.Equal(["tsconfig.json"], Lookup("""{ "name": "p", "main": "index.js" }"""));
        Assert.Equal(["configs/base.json", "configs/base.json.json", "configs/base.json/tsconfig.json", "tsconfig.json"], Lookup("""{ "name": "p", "tsconfig": "./configs/base.json" }"""));
        Assert.Equal(["configs/base.json", "configs/base/tsconfig.json", "tsconfig.json"], Lookup("""{ "name": "p", "tsconfig": "configs/base" }"""));
        Assert.Equal(["tsconfig.json"], Lookup("""{ "name": "p", "exports": { ".": "./tsconfig.json", "./strict": "./strict.json" }, "tsconfig": "x.json" }"""));
        Assert.Empty(Lookup("""{ "name": "p", "exports": { "./strict": "./strict.json" }, "tsconfig": "x.json" }"""));
        Assert.Equal(["x.json", "x.json.json", "x.json/tsconfig.json", "tsconfig.json"], Lookup("""{ "name": "p", "exports": null, "tsconfig": "x.json" }"""));

        foreach (var falsy in new[] { "false", "0", "-0.0", "\"\"" })
        {
            Assert.Equal(["x.json", "x.json.json", "x.json/tsconfig.json", "tsconfig.json"], Lookup($$"""{ "name": "p", "exports": {{falsy}}, "tsconfig": "x.json" }"""));
        }

        Assert.Equal(["tsconfig.base.json"], Lookup("""{ "name": "p", "exports": "./tsconfig.base.json" }"""));
        Assert.Equal(["a.json"], Lookup("""{ "name": "p", "exports": { ".": "./a.json", "require": "./b.json" } }"""));
        Assert.Empty(Lookup("""{ "name": "p", "exports": {}, "tsconfig": "x.json" }"""));
    }

    /// <summary>
    /// The <c>typesVersions</c> of a package with no <c>exports</c> map what TypeScript's lookup of a configuration asks of it, as
    /// TypeScript reads them: the paths of the first range that holds TypeScript, in the order JavaScript keeps the ranges - a
    /// number's first - and none where that one maps nothing, whatever a later one does. The name alone is the file its
    /// <c>tsconfig</c> field names, or <c>tsconfig</c>, mapped, then as it is named - never mapped where it stands above the
    /// package; a name under it is asked of one root of every pattern as it is written. Its directory says the first of itself to
    /// what extends it, whatever it is called. Red where the configuration is looked for as if the package mapped nothing.
    /// </summary>
    [Fact]
    public void APackagesTypesVersions_MapWhatTypeScriptsLookupAsksOfIt()
    {
        static string Mapped(string members)
            => Read("p/package.json", $$"""{ "name": "p", {{members}} }""").AddressRoots.Where(root => root.Prefix == $"{ConfigExtends.TypeScriptLookup}p/").Select(root => root.Mappings) is var mapped && mapped.Any()
                ? string.Join("; ", Assert.IsType<ExtractPathMappings>(Assert.Single(mapped)).Patterns.Select(pattern => $"{pattern.Pattern}: {string.Join(' ', pattern.Places)}")) : "none";
        static string Name(string members)
            => string.Join(' ', Read("p/package.json", $$"""{ "name": "p", {{members}} }""").AddressRoots.Where(root => root.Prefix == $"{ConfigExtends.TypeScriptLookup}p").Select(root => root.Directory));

        (string Members, string Mapped)[] expected =
        [
            (""" "typesVersions": { "<6": { "*": ["old/*"] }, ">=6": { "*": ["new/*"], "strict": ["./s.json", 1, "t"] }, "*": { "*": ["any/*"] } } """, "*: new/*; strict: ./s.json t"),
            (""" "typesVersions": { ">=4": { "*": ["a/*"] }, "7": { "*": ["b/*"] } } """, "*: b/*"),
            (""" "typesVersions": { "7 || bad": { "*": ["a/*"] }, "*": { "*": ["b/*"] } } """, "*: b/*"),
            (""" "typesVersions": { ">=5": null, "*": { "*": ["b/*"] } } """, "none"),
            (""" "typesVersions": { ">=5": {}, "*": { "*": ["b/*"] } } """, "none"),
            (""" "typesVersions": { "<5": { "*": ["a/*"] } } """, "none"),
            (""" "typesVersions": [{ "*": ["a/*"] }] """, "none"),
            (""" "exports": null, "typesVersions": { "*": { "*": ["a/*"] } } """, "*: a/*"),
            (""" "exports": "./x.json", "typesVersions": { "*": { "*": ["a/*"] } } """, "none"),
        ];

        Assert.Equal(expected, expected.Select(row => (row.Members, Mapped(row.Members))));

        const string All = """ "typesVersions": { "*": { "*": ["cfg/*"] } } """;

        Assert.Equal("cfg/tsconfig.json cfg/tsconfig/tsconfig.json tsconfig.json", Name(All));
        Assert.Equal(
            "cfg/base.json cfg/base.json.json cfg/base.json/tsconfig.json base.json base.json.json base.json/tsconfig.json tsconfig.json",
            Name($$""" "tsconfig": "./base.json", {{All}} """));
        Assert.Equal("../up.json ../up.json.json ../up.json/tsconfig.json tsconfig.json", Name($$""" "tsconfig": "../up.json", {{All}} """));
        Assert.Equal("tsconfig.json", Name(""" "typesVersions": { "*": { "x/*": ["cfg/*"] } } """));
        Assert.Equal("x.json", Name($$""" "exports": "./x.json", {{All}} """));

        var directory = Assert.Single(Read("p/package.json", $$"""{ {{All}} }""").DirectoryFiles!);
        Assert.Equal((CodeDirectoryLookups.Configuration, "cfg/tsconfig.json cfg/tsconfig/tsconfig.json"), (directory.Lookup, string.Join(' ', directory.Files)));
    }

    /// <summary>
    /// A package's <c>exports</c> give TypeScript's lookup of a configuration what TypeScript 6.0.3 takes of them
    /// (<c>src/compiler/moduleNameResolver.ts</c>): of an object, the <c>require</c>, <c>types</c>, <c>node</c> and
    /// <c>default</c> conditions and a <c>types@</c> one whose range holds TypeScript, in the order it writes them, an
    /// <c>import</c> none, and nothing after a <c>null</c>; of a list, its items in turn; a target beginning <c>./</c> with no <c>.</c>,
    /// <c>..</c> or <c>node_modules</c> segment after that, taken where it ends <c>.json</c> and with <c>.json</c> in place
    /// of a <c>.d.ts</c>, <c>.ts</c> or <c>.js</c> end, none else; every key but <c>.</c> one root's of the names under the
    /// package (<see cref="ConfigExtends.TypeScriptLookup"/>), each as it is written with its targets as they are, a key
    /// written twice its last value, the endings TypeScript takes the root's own; and no key where any begins otherwise than
    /// <c>.</c>, and no directory of the package's files (<see cref="ConfigExtends.TypeScriptFiles"/>) where it has
    /// <c>exports</c>, which it has where it has none.
    /// </summary>
    [Fact]
    public void APackagesExports_GiveTypeScriptsLookupOfANameUnderIt_WhatTypeScriptTakes()
    {
        static ExtractAddressRoot[] Lookups(string text)
            => [.. Read("p/package.json", text).AddressRoots.Where(root => root.Prefix.StartsWith("tsconfig", StringComparison.Ordinal))];
        static ExtractAddressRoot Main(string file) => new("tsconfig:p", file) { Whole = true };

        Assert.Equal(
            [
                Main("new.json"), Main("base.json"), Main("sub/other.json"), Main("tsconfig.json"),
                Exported(
                    "tsconfig:p/",
                    [new([".json", ".d.ts", ".ts", ".js"], [".json"])],
                    new("./strict", []),
                    new("./listed", ["./configs/a.json"]),
                    new("./bad", ["./configs/a.yaml", "./configs/plain", "./configs/a.d.ts"]),
                    new("./configs/", ["./src/configs/"]),
                    new("./configs/x", ["./x/"]),
                    new("./*", ["./all/*"]),
                    new("./more/*", ["./more/*.json", "./m/*", "./m/*/*"]),
                    new("./*.json", ["./j/*.json"]),
                    new("./pre*", ["./p/*"]),
                    new("./fixed/*", ["./fixed.json"]),
                    new("./esm", []),
                    new("./dir/", ["./d", "./d/"]),
                    new("./twice", ["./second.json"])),
            ],
            Lookups("""
                { "name": "p", "exports": {
                  ".": { "import": "./esm.json", "types@<6.0": "./old.json", "types@>=6.0": "./new.json", "require": ["bare.json", "./a/../up.json", "./missing.mjs", "./base.ts", "./sub\\other.json"], "default": "./tsconfig.json" },
                  "./strict": { "node": null, "default": "./configs/strict.json" },
                  "./listed": ["./configs/a.json", null, "./configs/b.json"],
                  "./bad": ["configs/a.json", "./configs/../a.json", "./configs\\..\\a.json", "./node_modules/a.json", "./configs/a.yaml", "./configs/plain", "./configs/a.d.ts"],
                  "./configs/": "./src/configs/",
                  "./configs/x": "./x/",
                  "./*": "./all/*",
                  "./more/*": ["./more/*.json", "./m/*", "./m/*/*"],
                  "./*.json": "./j/*.json",
                  "./pre*": "./p/*",
                  "./fixed/*": "./fixed.json",
                  "./esm": { "import": "./esm.json" },
                  "./dir/": ["./d", "./d/"],
                  "./twice": "./first.json",
                  "./twice": "./second.json"
                } }
                """));
        Assert.Equal([Main("a.json")], Lookups("""{ "name": "p", "exports": { ".": "./a.json", "require": "./b.json", "./x": "./x.json" } }"""));
        Assert.Equal([Main("tsconfig.json"), new ExtractAddressRoot("tsconfig-file:p/", "."), new ExtractAddressRoot("tsconfig-nested:p/", ".")], Lookups("""{ "name": "p" }"""));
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

            Assert.Equal((line, JsonOutline.NotAnObject, true), (mark.Line, mark.Kind, mark.Unread));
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
        EdgeAssert.Held(new CodeEdge("typescript:app/main.ts.go", "typescript:packages/shapes/src/geometry.ts.area", CodeEdgeKinds.Calls, 6, CodeConfidences.Unique), linked);
        EdgeAssert.Held(new CodeEdge("typescript:app/main.ts.go", "typescript:packages/shapes/src/parts/circle.ts.Circle", CodeEdgeKinds.Instantiates, 6, CodeConfidences.Unique), linked);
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
                ("file:app/x.js", "file:packages/cjs/lib/main.cjs", 4), ("file:app/x.js", "file:packages/dir/lib/index.js", 3), ("file:app/x.js", "file:packages/old/lib/deep.js", 2),
                ("file:app/x.js", "file:packages/old/lib/index.js", 1),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A package with no exports is each file its fields name that the repository holds - source, module, main, types - by its name
    /// and by a path to its directory alike, every one a candidate: which a run reads, a bundler's, Node's or TypeScript's, no file
    /// says. Its index stands only where no field names a file, and a package with exports is what they give alone. Red where the
    /// first field that names a file is taken for the package.
    /// </summary>
    [Fact]
    public void APackagesFields_EachNameOneItsEntryMayBe_EveryOneACandidate()
    {
        var linked = Link(
            ("packages/p/package.json", """{ "name": "p", "source": "src/p.js", "module": "esm/p.js", "main": "cjs/p.js", "types": "p.d.ts" }"""),
            ("packages/p/src/p.js", "exports.a = 1;"),
            ("packages/p/esm/p.js", "exports.a = 1;"),
            ("packages/p/cjs/p.js", "exports.a = 1;"),
            ("packages/p/p.d.ts", "export declare const a: number;"),
            ("packages/p/index.js", "exports.a = 1;"),
            ("packages/q/package.json", """{ "name": "q", "exports": "./e.js", "main": "m.js" }"""),
            ("packages/q/e.js", "exports.b = 1;"),
            ("packages/q/m.js", "exports.b = 1;"),
            ("app/x.js", "const p = require('p');\nconst dir = require('../packages/p');\nconst q = require('q');"));

        string[] fields = ["file:packages/p/cjs/p.js", "file:packages/p/esm/p.js", "file:packages/p/p.d.ts", "file:packages/p/src/p.js"];
        var imports = linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).ToList();
        Assert.Equal(fields, imports.Where(edge => edge.Line == 1).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.Equal(fields, imports.Where(edge => edge.Line == 2).Select(edge => edge.To).Order(StringComparer.Ordinal));
        Assert.All(imports.Where(edge => edge.Line is 1 or 2), edge => Assert.Equal(CodeConfidences.Candidates, edge.Confidence));
        Assert.Equal(("file:packages/q/e.js", CodeConfidences.Exact), Assert.Single(imports, edge => edge.Line == 3) is var one ? (one.To, one.Confidence) : default);

        var roots = Read("packages/p/package.json", """{ "name": "p", "main": "cjs/p.js", "types": "p.d.ts" }""").AddressRoots.Where(root => root.Prefix == "p").Select(root => (root.Directory, root.Either, root.Group));
        Assert.Equal([("cjs/p.js", true, 1), ("p.d.ts", true, 1), .. Indexes.Select(index => (index, false, 0))], roots);
    }

    /// <summary>
    /// A package whose <c>exports</c> name a file the tree does not hold - its build's output, kept out of the repository - is each
    /// file its fields name that the tree holds, every one a candidate, as a package that writes no <c>exports</c> is: its fields
    /// are candidates exactly where the tree holds none of what its <c>exports</c> give (<see cref="ExtractAddressRoot.Group"/>).
    /// Once that file comes the name is it alone, by a link made again by the change as by a whole link of the tree, and the
    /// fields are candidates again once it goes. Red where a target of the <c>exports</c> the tree does not hold leaves the first
    /// field that names a file standing alone, or where the fields stay beside the file once it comes.
    /// </summary>
    [Fact]
    public void APackageWhoseExportsNameNoFileOfTheTree_IsEachFileItsFieldsName_UntilAFileItsExportsGiveComes()
    {
        static (string From, string To, string Confidence)[] Imports(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => (edge.From, edge.To, edge.Confidence)).OrderBy(edge => edge.To, StringComparer.Ordinal)];

        (string Path, string Text)[] files =
        [
            ("p/package.json", """{ "name": "p", "exports": "./dist/index.js", "module": "esm/index.js", "main": "cjs/index.js" }"""),
            ("p/esm/index.js", "export const a = 1;"),
            ("p/cjs/index.js", "exports.a = 1;"),
            ("app/x.js", "const p = require('p');"),
        ];
        (string, string, string)[] fields = [("file:app/x.js", "file:p/cjs/index.js", CodeConfidences.Candidates), ("file:app/x.js", "file:p/esm/index.js", CodeConfidences.Candidates)];
        (string, string, string)[] built = [("file:app/x.js", "file:p/dist/index.js", CodeConfidences.Exact)];
        (string Path, string Text) dist = ("p/dist/index.js", "exports.a = 2;");

        var missing = Link(files);
        Assert.Equal(fields, Imports(missing));

        var come = CodeGraphLinker.RelinkChange(missing, [Extracted(dist.Path, dist.Text)], [], TreeRoots.Any);
        Assert.Equal(built, Imports(come));
        Assert.Equal(built, Imports(Link([.. files, dist])));

        var gone = CodeGraphLinker.RelinkChange(come, [], [dist.Path], TreeRoots.Any);
        Assert.Equal(fields, Imports(gone));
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

    /// <summary>What a package's entry is tried as last, and is for one that names none: its directory's index, then its source's, each as the importing file's language tries a path.</summary>
    private static IReadOnlyList<string> Indexes { get; } = [".", "src/index"];

    /// <summary>
    /// An export's conditions nested a hundred thousand deep are read on a stack of the reader's own, in a child given a
    /// small stack: the file the innermost one names is the package's entry. A walk of the conditions that recursed once a
    /// level would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ConditionsAHundredThousandDeep_AreReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "x.js", ""), await ChildRun.MethodAsync(typeof(NpmExtractorTests), nameof(HundredThousandConditions), TestContext.Current.CancellationToken));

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
    /// A package imports each path its <c>jest</c> and <c>mocha</c> sections load, however deep it is
    /// written - one written as a path, from its directory or Jest's <c>rootDir</c>, as a module is looked for but never
    /// as a directory's index, and one that only its extension says is a file as written - and none a key chooses files
    /// by, passes over or measures, none that is a package, a pattern, a mapping's or an address, none of a tool that
    /// only checks code but what the extends of ESLint's and stylelint's configurations names, as each tool finds it, and none
    /// of its own entries; and what its <c>babel</c> configuration names as Babel finds it - a preset by the name
    /// <c>standardizeName</c> gives it, a path as Node tries one - and nothing it chooses files by.
    /// </summary>
    [Fact]
    public void WhatAPackagesSectionsLoad_IsImported_AndNothingTheyChooseOrThePackageIs()
    {
        static string Module(int line, string path)
            => $"{line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {path}{string.Concat(new[] { ".js", ".cjs", ".mjs", ".ts", ".cts", ".mts", ".jsx", ".tsx", ".json" }.Select(extension => $" | {path}{extension}"))}";

        Assert.Equal(
            [
                "9: eslint.js | eslint.js.js | eslint.js.json | eslint.js/package.json by main | eslint.js/index.js | eslint.js/index.json",
                "9: address stylelint-config-standard | stylelint-config-standard.js | stylelint-config-standard.json | stylelint-config-standard/index.js | exports:stylelint-config-standard/index.js | stylelint-config-standard/index.json | exports:stylelint-config-standard/index.json",
                "2: address @babel/preset-env",
                "2: babel-plugin | babel-plugin.js | babel-plugin.json | babel-plugin/package.json by main | babel-plugin/index.js | babel-plugin/index.json",
                "2: ../shared | ../shared.js | ../shared.json | ../shared/package.json by main | ../shared/index.js | ../shared/index.json",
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
                  "eslintConfig": { "extends": "./eslint.js", "plugins": ["./p.js"] }, "stylelint": { "extends": ["stylelint-config-standard"] }, "prettier": { "extends": "./q.js" }, "main": "./main.js", "bin": { "run": "./bin.js" }, "types": "./main.d.ts", "browser": "./browser.js",
                  "mocha": { "require": ["./hooks", "test/start.ts", "ts-node/register"], "spec": ["./f.js"], "watchFiles": ["./g.js"], "watch-files": ["./h.js"], "files": ["./i.js"], "include": ["./j.js"], "exclude": ["./k.js"] }
                }
                """));
    }

    /// <summary>
    /// What a runner's configuration loads by a path of the machine - one a separator begins, or a disk's, either separator -
    /// is that path as it stands, tried as Node tries a module, whatever root the configuration names the rest from: alike in a
    /// package's section, in one written as JSON, as YAML and as code, where one merged in from another file names it from none
    /// of that one's roots. Linked, it is the tree's file at that path where the tree stands, and no file of the package's own
    /// directory at <c>app/test/setup.js</c>. Red where the path is joined to the configuration's directory or its root.
    /// </summary>
    [Fact]
    public void WhatARunnersConfigurationLoadsByAPathOfTheMachine_IsTheMachines_HoweverItIsWritten()
    {
        static (string Target, int Line, bool Fallback)[] Module(string path, int line = 1)
            => [(path, line, false), .. new[] { ".js", ".cjs", ".mjs", ".ts", ".cts", ".mts", ".jsx", ".tsx", ".json" }.Select(extension => (path + extension, line, true))];

        (ICodeGraphExtractor Reader, string Path, string Text, (string Target, int Line, bool Fallback)[] Machine)[] read =
        [
            (new NpmExtractor(), "web/package.json", """{ "jest": { "rootDir": "src", "setupFiles": ["/app/test/setup.js", "C:\\app\\other"] } }""", [.. Module("/app/test/setup.js"), .. Module("C:/app/other")]),
            (new JsonExtractor(), "web/jest.config.json", """{ "rootDir": "src", "setupFiles": ["/app/test/setup.js", "C:\\app\\other"] }""", [.. Module("/app/test/setup.js"), .. Module("C:/app/other")]),
            (new YamlExtractor(), "web/.mocharc.yml", "require: /app/test/setup.js", Module("/app/test/setup.js")),
            (new JavaScriptExtractor(), "web/jest.config.js", "module.exports = { rootDir: 'src', setupFiles: ['/app/test/setup.js'] };", Module("/app/test/setup.js")),
            (new JavaScriptExtractor(), "web/vitest.config.js", "import base from './vite.config.js';\nexport default mergeConfig(base, { test: { setupFiles: ['/app/test/setup.js'] } });", Module("/app/test/setup.js", line: 2)),
        ];

        foreach (var (reader, path, text, machine) in read)
        {
            var extract = reader.Extract(new CodeFileInput(path, text));
            List<ExtractImport> named = [.. extract.Imports.Where(import => import.Form == CodeImportForms.Machine)];

            Assert.Equal(machine, named.Select(import => (import.Target, import.Line, import.Fallback)));
            Assert.All(named, import => Assert.Null(import.RootFrom));
            Assert.DoesNotContain(extract.Imports, import => import.Form != CodeImportForms.Machine && import.Target.Contains("setup", StringComparison.Ordinal));
            Assert.Null(extract.WithDigests(text).Problem(reader.Language, text.Count(character => character == '\n') + 1));

            var linked = CodeGraphLinker.Link(
                [
                    new CodeGraphFile(path, reader.Language, extract),
                    new CodeGraphFile("test/setup.js", "javascript", new FileExtract([])),
                    new CodeGraphFile("web/app/test/setup.js", "javascript", new FileExtract([])),
                    new CodeGraphFile("web/src/app/test/setup.js", "javascript", new FileExtract([])),
                ],
                new CodeGraphTreeRoot("/app", () => StringComparer.Ordinal));

            Assert.Equal(["file:test/setup.js"], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).Select(edge => edge.To));
        }
    }

    /// <summary>
    /// A package's ESLint and stylelint configurations import what the <c>extends</c> of each of their <c>overrides</c> names,
    /// as each tool reads it: ESLint each override as a configuration of its own, however deep, in the order they are
    /// written; stylelint its own overrides alone, whose own it merges but never applies; an item that is no object none. A
    /// directory's main is tried before its index by ESLint, and after it by stylelint.
    /// </summary>
    [Fact]
    public void APackagesEslintAndStylelintConfigurations_ImportWhatTheirOverridesExtend_AsEachToolReadsThem()
    {
        static string Eslint(int line, string path)
            => $"{line.ToString(System.Globalization.CultureInfo.InvariantCulture)}: {path} | {path}.js | {path}.json | {path}/package.json by main | {path}/index.js | {path}/index.json";

        Assert.Equal(
            [Eslint(3, "a.js"), Eslint(5, "b.js"), Eslint(6, "c.js"), Eslint(8, "f.js"), "13: d.js | d.js.js | d.js.json | d.js/index.js | d.js/index.json | d.js/package.json by main"],
            ProjectExtracts.Written(new NpmExtractor(), "package.json", """
                {
                  "eslintConfig": {
                    "extends": "./a.js",
                    "overrides": [
                      { "files": ["*.ts"], "extends": ["./b.js"], "overrides": [
                        { "files": ["x.ts"], "extends": "./c.js" }] },
                      1,
                      { "files": ["*.md"], "extends": "./f.js" }
                    ]
                  },
                  "stylelint": {
                    "overrides": [
                      { "files": ["*.css"], "extends": "./d.js", "overrides": [
                        { "files": ["x.css"], "extends": "./e.js" }] }
                    ]
                  }
                }
                """));
    }

    /// <summary>
    /// A package imports the file a script gives one of its tools by an option, written in one word with its value or as
    /// the word after it, whatever its quotes and its separators: a configuration as written, and a module as one is
    /// looked for. A compiler's project, and each it is told to build, is the file given or else the one in that
    /// directory. A path of the machine - one a separator begins, or a disk's letter, a colon and a separator - is the
    /// machine's, as it stands. An option of a command that names no such tool, one that names no file, a value that is
    /// another option or no path - one from a disk's own current directory (<c>C:a.json</c>) among them - and a word that is no
    /// option's value give none.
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
        Assert.Empty(Given("jest --config --watch a.json -c *.json --project={a.json} --config=https://a.example/b.json --config C:a.json"));
        Assert.Equal(["1: machine /a.json", "1: machine C:/a.json", "1: machine D:/b.json"], Given("jest --config /a.json --config C:/a.json --config=D:\\\\b.json"));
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
    /// address, and a dependency so called is no reference. What a package exports is the one root its name and a <c>/</c>
    /// end, every key of it in it, however long the name: which file a key gives is told where a name asks
    /// (<see cref="PackageExportsTests"/>), and no key is a root of its own.
    /// </summary>
    [Fact]
    public void WhatCanBeNoName_IsNone_AndWhatAPackageExports_IsOneRootOfEveryKey_HoweverLongItsName()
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

        var exported = Assert.Single(
            Read("package.json", $$"""{ "name": "{{longest}}", "exports": { "./b": "./x.js", "./cc": "./y.js" } }""").AddressRoots,
            root => root.Prefix != longest && root.Prefix.StartsWith(NodePaths.ExportsLookup, StringComparison.Ordinal));

        Assert.Equal($"{NodePaths.ExportsLookup}{longest}/", exported.Prefix);
        Assert.Equal([("./b", "./x.js"), ("./cc", "./y.js")], exported.Exports!.Select(key => (key.Key, Assert.Single(key.Targets))));
        Assert.DoesNotContain(
            Read("package.json", $$"""{ "name": "{{longest}}", "exports": { "./b": "./x.js", "./cc": "./y.js" } }""").AddressRoots,
            root => root.Prefix.StartsWith($"{longest}/", StringComparison.Ordinal));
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

    /// <summary>
    /// An import of a name under a package finds what the one key the name picks gives it, the name as the import writes it:
    /// a key's own file before a pattern's, the file TypeScript's source for a <c>.js</c> first; a pattern with more after its
    /// <c>*</c>, and one whose <c>*</c> follows no <c>/</c>; and never a pattern by another path the import would be tried as,
    /// a directory of the package its exports do not give, or a name that goes up out of what a <c>*</c> stands for.
    /// </summary>
    [Fact]
    public void Linked_AnImportOfANameUnderAPackage_FindsWhatTheOneKeyItPicksGives()
    {
        var linked = Link(
            ("p/package.json", """{ "name": "p", "exports": { "./x.js": "./src/x.js", "./*": "./lib/*", "./ui/*.js": "./ui/src/*.js", "./icons*": "./assets/icons*", "./gone.js": null } }"""),
            ("p/src/x.ts", "export const x = 1;"),
            ("p/lib/x.ts", "export const x = 2;"),
            ("p/lib/plain.ts", "export const l = 1;"),
            ("p/lib/gone.ts", "export const g = 1;"),
            ("p/ui/src/button.tsx", "export const b = 1;"),
            ("p/ui/button.ts", "export const b = 2;"),
            ("p/assets/icons-dark.ts", "export const i = 1;"),
            ("app/main.ts", """
                import { x } from 'p/x.js';
                import { b } from 'p/ui/button.js';
                import { i } from 'p/icons-dark';
                import { l } from 'p/plain';
                import { g } from 'p/gone.js';
                import { s } from 'p/src/x.js';
                import { o } from 'p/../src/x.js';
                """));

        Assert.Equal(
            [
                ("file:app/main.ts", "file:p/src/x.ts", 1), ("file:app/main.ts", "file:p/ui/src/button.tsx", 2), ("file:app/main.ts", "file:p/assets/icons-dark.ts", 3),
                ("file:app/main.ts", "file:p/lib/plain.ts", 4),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/main.ts").OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// The key a name picks decides, its file there or not, for an import of code and for a configuration's <c>extends</c>:
    /// while the repository holds none of the files it gives, neither imports anything, though another key takes the name and
    /// its file stands; each is found by a link made again once a file of that key's comes, and lost again as it goes.
    /// </summary>
    [Fact]
    public void Linked_TheKeyANamePicks_DecidesWhereItsFileIsMissing_AndIsFoundOnceItIsThere()
    {
        static (string From, string To)[] Imports(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From.StartsWith("file:app/", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal)];

        (string Path, string Text)[] files =
        [
            ("p/package.json", """{ "name": "p", "exports": { "./x": "./dist/x.js", "./*": "./src/*", "./strict.json": "./dist/strict.json", "./*.json": "./configs/*.json" } }"""),
            ("p/src/x.ts", "export const x = 1;"),
            ("p/src/y.ts", "export const y = 1;"),
            ("p/configs/strict.json", "{}"),
            ("p/configs/loose.json", "{}"),
            ("app/main.ts", "import { x } from 'p/x';"),
            ("app/other.ts", "import { y } from 'p/y';"),
            ("app/tsconfig.json", """{ "extends": "p/strict.json" }"""),
            ("app/tsconfig.lib.json", """{ "extends": "p/loose.json" }"""),
        ];
        (string, string)[] others = [("file:app/other.ts", "file:p/src/y.ts"), ("file:app/tsconfig.lib.json", "file:p/configs/loose.json")];

        var missing = Link(files);
        Assert.Equal(others, Imports(missing));

        var come = CodeGraphLinker.RelinkChange(missing, [Extracted("p/dist/x.js", "export const x = 2;"), Extracted("p/dist/strict.json", "{}")], [], TreeRoots.Any);
        Assert.Equal(
            [("file:app/main.ts", "file:p/dist/x.js"), others[0], ("file:app/tsconfig.json", "file:p/dist/strict.json"), others[1]],
            Imports(come));

        var gone = CodeGraphLinker.RelinkChange(come, [], ["p/dist/x.js", "p/dist/strict.json"], TreeRoots.Any);
        Assert.Equal(others, Imports(gone));
    }

    /// <summary>
    /// What a package's <c>*</c> stands for goes in its target by the rule of who looks for it: an import of code as Node puts it,
    /// each <c>$</c> one, and a configuration's <c>extends</c> as TypeScript's <c>replace</c> puts it, <c>$$</c> a <c>$</c>. Red
    /// where the two read it alike.
    /// </summary>
    [Fact]
    public void Linked_ANameWithADollar_IsReadByTheRuleOfWhoLooksForIt()
    {
        var linked = Link(
        [
            ("p/package.json", """{ "name": "p", "exports": { "./*": ["./src/*", "./src/*.json"] } }"""),
            ("p/src/$$a.js", "export const a = 2;"),
            ("p/src/$a.js", "export const a = 1;"),
            ("p/src/$$a.json", "{}"),
            ("p/src/$a.json", "{}"),
            ("app/main.ts", "import { a } from 'p/$$a';"),
            ("app/tsconfig.json", """{ "extends": "p/$$a" }"""),
        ]);

        Assert.Equal(
            [("file:app/main.ts", "file:p/src/$$a.js"), ("file:app/main.ts", "file:p/src/$$a.json"), ("file:app/tsconfig.json", "file:p/src/$a.json")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From.StartsWith("file:app/", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).OrderBy(edge => edge.From, StringComparer.Ordinal));
    }

    /// <summary>
    /// What another file gives an import - a name of the package's own, a package's name, the directory it names, a name its
    /// <c>exports</c> give, a project's mapping - is tried as the importing file's language tries a path: JavaScript's is the file
    /// Node loads, whatever declarations stand beside it, and TypeScript's the declarations, as a relative import's is; and where
    /// only its source stands, both reach that. A whole link and one made again as the file Node loads comes and goes give one
    /// answer. Red where one order is asked for both languages, and where a kept answer does not hold the language.
    /// </summary>
    [Fact]
    public void Linked_WhatAnotherFileGives_IsTriedByTheImportingFilesLanguage()
    {
        const string Text = "export function a() {}";
        string[] names = ["#db", "@acme/q", "./r", "@acme/e", "@acme/e/sub", "@m"];
        string[] files = ["db", "q/lib/main", "r/lib/main", "e/out/entry", "e/out/sub", "maps/m"];
        var use = string.Join('\n', names.Select((name, at) => $"import {{ a as a{at} }} from '{name}';"));

        (string Path, string Text)[] tree =
        [
            ("package.json", """{ "imports": { "#db": "./db.js" } }"""),
            ("tsconfig.json", """{ "compilerOptions": { "paths": { "@m": ["./maps/m"] } } }"""),
            ("q/package.json", """{ "name": "@acme/q", "main": "./lib/main.js" }"""),
            ("r/package.json", """{ "main": "./lib/main.js" }"""),
            ("e/package.json", """{ "name": "@acme/e", "exports": { ".": "./out/entry.js", "./sub": "./out/sub.js" } }"""),
            ("use.js", use), ("use.ts", use),
        ];
        (string Path, string Text)[] loaded = [.. files.Select(file => ($"{file}.js", Text))];
        (string Path, string Text)[] declared = [.. files.Select(file => ($"{file}.d.ts", "export declare function a(): void;"))];
        (string Path, string Text)[] sources = [.. files.Select(file => ($"{file}.ts", Text))];

        static string[] Reached(CodeGraphLinked linked, string from)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == $"file:{from}").OrderBy(edge => edge.Line).Select(edge => edge.To)];
        string[] With(string extension) => [.. files.Select(file => $"file:{file}{extension}")];

        var both = Link([.. tree, .. loaded, .. declared]);
        Assert.Equal(With(".js"), Reached(both, "use.js"));
        Assert.Equal(With(".d.ts"), Reached(both, "use.ts"));
        Assert.All(both.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From.StartsWith("file:use.", StringComparison.Ordinal)), edge => Assert.Equal(CodeConfidences.Exact, edge.Confidence));

        // The source alone is what both reach.
        var source = Link([.. tree, .. sources]);
        Assert.Equal(With(".ts"), Reached(source, "use.js"));
        Assert.Equal(With(".ts"), Reached(source, "use.ts"));

        // The file Node loads come and gone: JavaScript's import moves to it and back, TypeScript's stays its declarations'.
        var before = Link([.. tree, .. declared]);
        var come = CodeGraphLinker.RelinkChange(before, [.. loaded.Select(file => Extracted(file.Path, file.Text))], [], TreeRoots.Any);
        var gone = CodeGraphLinker.RelinkChange(come, [], [.. loaded.Select(file => file.Path)], TreeRoots.Any);

        Assert.Equal(With(".d.ts"), Reached(before, "use.js"));
        Assert.Equal(both.Edges, come.Edges);
        Assert.Equal(before.Edges, gone.Edges);
    }

    /// <summary>
    /// Which of a package's conditions a run takes no file says: every file they may give that the tree holds is a candidate - of
    /// the package's entry, of a name under it, and of a name of the importing package's own, a package it names among them - and
    /// the file shows the sign of it; one that alone stands is it, exactly, whichever condition it is of; and a field of the
    /// package beside its exports is asked only where they give no file. A link made again as one comes and goes is the whole
    /// link. Red where the first that stands is taken, for exports and for imports alike.
    /// </summary>
    [Fact]
    public void Linked_EveryFileAPackagesConditionsMayGive_IsACandidate()
    {
        (string Path, string Text)[] tree =
        [
            ("p/package.json", """{ "name": "p", "main": "./main.js", "exports": { ".": { "import": "./esm/index.mjs", "require": "./cjs/index.cjs" }, "./x": { "node": "./x.node.js", "default": ["./x.js", "./x.old.js"] } } }"""),
            ("p/main.js", "export const a = 1;"), ("p/esm/index.mjs", "export const a = 1;"), ("p/x.js", "export const a = 1;"), ("p/x.old.js", "export const a = 1;"),
            ("app/package.json", """{ "imports": { "#db": { "node": "p", "default": "./db.js" } } }"""),
            ("app/db.js", "export const a = 1;"),
            ("app/use.js", "import { a } from 'p';\nimport { a as b } from 'p/x';\nimport { a as c } from '#db';"),
        ];
        (string Path, string Text) cjs = ("p/cjs/index.cjs", "exports.a = 1;"), node = ("p/x.node.js", "export const a = 1;");

        static (string To, int Line, string Confidence)[] Reached(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/use.js").OrderBy(edge => edge.Line).ThenBy(edge => edge.To, StringComparer.Ordinal).Select(edge => (edge.To, edge.Line, edge.Confidence))];

        var whole = Link([.. tree, cjs, node]);
        (string, int, string)[] every =
        [
            ("file:p/cjs/index.cjs", 1, CodeConfidences.Candidates), ("file:p/esm/index.mjs", 1, CodeConfidences.Candidates),
            ("file:p/x.js", 2, CodeConfidences.Candidates), ("file:p/x.node.js", 2, CodeConfidences.Candidates), ("file:p/x.old.js", 2, CodeConfidences.Candidates),
            ("file:app/db.js", 3, CodeConfidences.Candidates), ("file:p/cjs/index.cjs", 3, CodeConfidences.Candidates), ("file:p/esm/index.mjs", 3, CodeConfidences.Candidates),
        ];

        Assert.Equal(every, Reached(whole));
        Assert.Contains(CodeGraphLimit.CandidateImports, whole.Signs["file:app/use.js"]);

        var fewer = Link(tree);
        Assert.Equal(
            [
                ("file:p/esm/index.mjs", 1, CodeConfidences.Exact), ("file:p/x.js", 2, CodeConfidences.Candidates), ("file:p/x.old.js", 2, CodeConfidences.Candidates),
                ("file:app/db.js", 3, CodeConfidences.Candidates), ("file:p/esm/index.mjs", 3, CodeConfidences.Candidates),
            ],
            Reached(fewer));

        var come = CodeGraphLinker.RelinkChange(fewer, [Extracted(cjs.Path, cjs.Text), Extracted(node.Path, node.Text)], [], TreeRoots.Any);
        var gone = CodeGraphLinker.RelinkChange(come, [], [cjs.Path, node.Path], TreeRoots.Any);

        Assert.Equal(whole.Edges, come.Edges);
        Assert.Equal(fewer.Edges, gone.Edges);

        // None of its exports' files: its fields, the first alone.
        Assert.Equal(("file:p/main.js", 1, CodeConfidences.Exact), Reached(Link([.. tree.Where(file => file.Path != "p/esm/index.mjs")]))[0]);
    }

    /// <summary>Every file a package's conditions may give is taken in work linear in what its manifest writes, for its entry, a name under it and one of the importer's own (each step counted, by <see cref="DssHarness.Core.Work"/>).</summary>
    [Fact]
    public void Linked_TheFilesOfAPackagesConditions_AreTakenInWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                string Conditions(string directory) => $"{{ {string.Join(", ", Enumerable.Range(0, size).Select(at => $"\"c{at}\": \"./{directory}/f{at}.js\""))} }}";

                CodeGraphFile[] files =
                [
                    Extracted("p/package.json", $"{{ \"name\": \"p\", \"exports\": {{ \".\": {Conditions("a")}, \"./x\": {Conditions("b")} }} }}"),
                    Extracted("app/package.json", $"{{ \"imports\": {{ \"#x\": {Conditions("c")} }} }}"),
                    .. new[] { "p/a", "p/b", "app/c" }.SelectMany(directory => Enumerable.Range(0, size).Select(at => Extracted($"{directory}/f{at}.js", "export const a = 1;"))),
                    Extracted("app/use.js", "import { a } from 'p';\nimport { a as b } from 'p/x';\nimport { a as c } from '#x';"),
                ];

                return () => Assert.Equal(3 * size, CodeGraphLinker.Link(files, TreeRoots.Any).Edges.Count(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From == "file:app/use.js"));
            },
            10,
            "the files a package's conditions may give");

    /// <summary>
    /// A package's name a manifest's <c>imports</c> give is mapped by the project of the file that imports the name, as TypeScript
    /// asks its options wherever the name is written, and looked up from the manifest's directory where that maps it to no file:
    /// a mapping only the importing file's project holds, one nearer than the manifest's that maps it elsewhere, and none for a
    /// file outside that project. A whole link and one made again as the nearer project comes and goes give one answer. Red
    /// where the manifest's own place asks, and where the answer is kept by the manifest and the name alone.
    /// </summary>
    [Fact]
    public void Linked_APackagesNameAnOwnNameGives_IsMappedByTheImportingFilesProject()
    {
        const string Use = "import { a } from '#db';", Text = "export const a = 1;";
        (string Path, string Text)[] tree =
        [
            ("package.json", """{ "imports": { "#db": "@acme/db" } }"""),
            ("packages/db/package.json", """{ "name": "@acme/db", "main": "./dist/index.js" }"""),
            ("packages/db/lib/db.ts", Text), ("packages/db/mock.ts", Text),
            ("src/tsconfig.json", """{ "compilerOptions": { "paths": { "@acme/db": ["../packages/db/lib/db.ts"] } } }"""),
            ("src/use.ts", Use), ("src/in/use.ts", Use), ("other/use.ts", Use),
        ];
        var nearer = ("src/in/tsconfig.json", """{ "compilerOptions": { "paths": { "@acme/db": ["../../packages/db/mock.ts"] } } }""");
        var built = ("packages/db/dist/index.js", Text);

        static (string, string)[] Reached(CodeGraphLinked linked)
            => [.. linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports && edge.From.EndsWith("use.ts", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).Order()];

        var first = Link(tree);
        Assert.Equal([("file:src/in/use.ts", "file:packages/db/lib/db.ts"), ("file:src/use.ts", "file:packages/db/lib/db.ts")], Reached(first));

        var whole = Link([.. tree, nearer, built]);
        Assert.Equal(
            [("file:other/use.ts", "file:packages/db/dist/index.js"), ("file:src/in/use.ts", "file:packages/db/mock.ts"), ("file:src/use.ts", "file:packages/db/lib/db.ts")],
            Reached(whole));

        var come = CodeGraphLinker.RelinkChange(first, [Extracted(nearer.Item1, nearer.Item2), Extracted(built.Item1, built.Item2)], [], TreeRoots.Any);
        var gone = CodeGraphLinker.RelinkChange(come, [], [nearer.Item1, built.Item1], TreeRoots.Any);

        Assert.Equal(whole.Edges, come.Edges);
        Assert.Equal(first.Edges, gone.Edges);
    }

    /// <summary>The root of every key <paramref name="exports"/> a package in its file's directory writes, each path given taken as <paramref name="endings"/> say, its <c>$</c> sequences read, where the lookup is TypeScript's of a configuration, and as code tries a path, each one of several, where they say nothing.</summary>
    private static ExtractAddressRoot Exported(string prefix, IReadOnlyList<ExtractEnding>? endings, params ExtractExport[] exports) => new(prefix, ".") { Exports = exports, Endings = endings, Sequences = endings is not null, Either = endings is null };

    private static FileExtract Read(string path, string text) => new NpmExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>The files linked together, each read by the implementation that claims it.</summary>
    internal static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => Extracted(file.Path, file.Text))], TreeRoots.Any);

    /// <summary>
    /// The file at <paramref name="path"/> of <paramref name="text"/>, read by the implementation that claims it - by the
    /// fallback where none does, as the graph reads it.
    /// </summary>
    internal static CodeGraphFile Extracted(string path, string text)
    {
        var extractor = CodeGraphExtractors.OfThisBuild.ClaimantsOf(path) is [var claimant, ..] ? claimant.Extractor : CodeGraphExtractors.OfThisBuild.Fallback;
        return new CodeGraphFile(path, extractor.Language, extractor.Extract(new CodeFileInput(path, text)));
    }
}
