using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A Dart package's pubspec, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class PubspecExtractorTests : CodeGraphExtractorContractTests<PubspecExtractor>
{
    private const string App = """
        name: app
        description: The app. It draws shapes.
        environment:
          sdk: ^3.5.0

        dependencies:
          shapes:
            path: ../shapes
          http: ^1.2.0
          tools:
            git: https://example.com/tools.git

        dev_dependencies:
          testing:
            path: ../../testing

        dependency_overrides:
          geometry:
            path: ../geometry
        """;

    private const string Shapes = """
        name: shapes
        dependencies:
          geometry: {path: ../geometry}
        """;

    private const string Geometry = """
        # A package of geometry.
        name: geometry
        """;

    private const string Testing = """
        name: testing
        """;

    private const string Look = """
        name: look
        flutter:
          assets:
            - ../app/pubspec.yaml
            - packages/look/icons/
          fonts:
            - fonts: [{asset: fonts/a.ttf}]
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("packages/look/pubspec.yaml", Look)
        {
            Edges = [new("pubspec:packages/look/pubspec.yaml", "file:packages/app/pubspec.yaml", CodeEdgeKinds.Includes, 4, CodeConfidences.Exact)],
        },
        new("packages/app/pubspec.yaml", App)
        {
            Nodes = [new("pubspec:packages/app/pubspec.yaml", CodeNodeKinds.Project, (1, 19))],
            Edges =
            [
                new("pubspec:packages/app/pubspec.yaml", "pubspec:packages/shapes/pubspec.yaml", CodeEdgeKinds.ProjectReference, 7, CodeConfidences.Unique),
                new("pubspec:packages/app/pubspec.yaml", "pubspec:testing/pubspec.yaml", CodeEdgeKinds.ProjectReference, 14, CodeConfidences.Unique),
                new("pubspec:packages/app/pubspec.yaml", "pubspec:packages/geometry/pubspec.yaml", CodeEdgeKinds.ProjectReference, 18, CodeConfidences.Unique),
            ],
        },
        new("packages/shapes/pubspec.yaml", Shapes)
        {
            Nodes = [new("pubspec:packages/shapes/pubspec.yaml", CodeNodeKinds.Project, (1, 3))],
            Edges = [new("pubspec:packages/shapes/pubspec.yaml", "pubspec:packages/geometry/pubspec.yaml", CodeEdgeKinds.ProjectReference, 3, CodeConfidences.Unique)],
        },
        new("packages/geometry/pubspec.yaml", Geometry) { Nodes = [new("pubspec:packages/geometry/pubspec.yaml", CodeNodeKinds.Project, (1, 2))] },
        new("testing/pubspec.yaml", Testing) { Nodes = [new("pubspec:testing/pubspec.yaml", CodeNodeKinds.Project, (1, 1))] },
    ];

    /// <summary>
    /// A package is a project named by its name, its header the line that names it and its summary its description's first
    /// sentence; each package it depends on by a path - in its dependencies, its dev dependencies and its overrides - is a
    /// reference to that package by its name, and one from a host or from git is none; its address root is its lib/.
    /// </summary>
    [Fact]
    public void APackage_IsNamedByItsName_ReferencesWhatItDependsOnByAPath_AndRootsItsAddressesAtItsLib()
    {
        var extract = Read("packages/app/pubspec.yaml", App);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("app", "name: app", "The app."), (node.Name, node.Signature, node.Summary));
        Assert.Equal(
            [("shapes", 7), ("testing", 14), ("geometry", 18)],
            extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.All(extract.References, reference => Assert.Equal(CodeEdgeKinds.ProjectReference, reference.Kind));
        Assert.Equal([new ExtractAddressRoot("package:app/", "lib")], extract.AddressRoots);
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A file that is no mapping of keys - one that does not parse, one that holds an alias, a list - is a project named
    /// by its file, nothing in it read, the line it stops at marked dynamic; one with no name declares no address root.
    /// </summary>
    [Fact]
    public void AFileThatIsNoMapping_IsAProjectOfItsFileName_NothingReadAndTheLineItStopsAtMarked()
    {
        foreach (var (text, line) in new[]
        {
            ("name: app\ndependencies: [\n", 2), ("base: &b\n  path: x\ndependencies:\n  a: *b\n", 4), ("- a\n- b\n", 1), ("", 1), ("name: a\n---\nname: b\n", 1),
        })
        {
            var extract = Read("pubspec.yaml", text);

            Assert.Equal("pubspec.yaml", Assert.Single(extract.Nodes).Name);
            Assert.Empty(extract.References);
            Assert.Empty(extract.AddressRoots);
            var mark = Assert.Single(extract.Dynamic);

            Assert.Equal((line, PubspecExtractor.NotAMapping, true), (mark.Line, mark.Kind, mark.Unread));
            Assert.Null(extract.Items);
            CodeGraphContract.Signed(new PubspecExtractor(), extract, "pubspec.yaml");
        }

        var unnamed = Read("tool/pubspec.yaml", "description: no name\n");
        Assert.Empty(unnamed.AddressRoots);
        Assert.Empty(unnamed.Dynamic);
    }

    /// <summary>
    /// A pubspec nested forty levels deep - past the thirty-two its reader once refused - is read whole: its package
    /// named, what it depends on by a path a reference, its address root declared, and no line marked.
    /// </summary>
    [Fact]
    public void APubspecNestedFortyDeep_IsRead()
    {
        var deep = "name: app\ndependencies:\n  shapes:\n    path: ../shapes\nflutter:\n"
            + string.Concat(Enumerable.Range(0, 40).Select(level => new string(' ', 2 * level + 2) + $"k{level}:\n"))
            + new string(' ', 82) + "v: 1\n";

        var extract = Read("pubspec.yaml", deep);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("app", "name: app", 1, 46), (node.Name, node.Signature, node.Start, node.End));
        Assert.Equal([("shapes", 3)], extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.Equal([new ExtractAddressRoot("package:app/", "lib")], extract.AddressRoots);
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A package imports what Dart's and Flutter's tools look for, whether it parses or not: beside it what they look for
    /// there alone, and there and in each directory above it what pub resolved and the version of Flutter it runs.
    /// </summary>
    [Fact]
    public void WhatThePackagesToolsLookFor_IsImported_AtEachLevelWhereTheyLookThere()
    {
        string[] beside =
        [
            "dart_test.yaml", "build.yaml", "l10n.yaml", "flutter_test_config.dart", "test/flutter_test_config.dart", "integration_test/flutter_test_config.dart",
            "hook/build.dart", "hook/link.dart",
        ];
        string[] above = ["pubspec.lock", "pubspec_overrides.yaml", ".fvmrc", ".fvm/fvm_config.json"];

        ProjectExtracts.Found(new PubspecExtractor(), "pubspec.yaml", "name: app\n", beside, above);
        ProjectExtracts.Found(new PubspecExtractor(), "packages/app/pubspec.yaml", "- a\n", beside, above);
    }

    /// <summary>
    /// A package takes in each asset, shader and font its flutter section bundles - one that ends with a separator the
    /// files directly in that directory, whatever its flavor and whether its component is deferred - each under the key
    /// another package's code finds it by; one written as that key itself also where a package's own such files stand,
    /// below its lib/; and what another package's key names only where this one holds it. A package whose name is none,
    /// or holds a brace, gives no key.
    /// </summary>
    [Fact]
    public void WhatThePackageBundles_IsWhatItTakesIn_UnderTheKeyAnotherPackageFindsItBy()
    {
        const string Flutter = """
            flutter:
              uses-material-design: true
              assets:
                - assets/logo.png
                - ./assets/icons/
                - path: assets/free/
                  flavors: [free]
                - packages/app/themes/dark.json
                - packages/app/icons/
                - packages/other/a.png
                - {flavors: [none]}
                - ""
              shaders:
                - shaders/ink.frag
              fonts:
                - family: Inter
                  fonts:
                    - asset: fonts/Inter.ttf
                    - asset: fonts/Inter-Bold.ttf
                      weight: 700
                - family: None
              deferred-components:
                - name: more
                  libraries: []
                  assets:
                    - more/
            """;

        Assert.Equal(
            [
                "5: assets/logo.png = packages/app/{path}",
                "6: assets/icons/* = packages/app/{path}",
                "7: assets/free/* = packages/app/{path}",
                "9: packages/app/themes/dark.json = packages/app/{path}",
                "9: lib/themes/dark.json = packages/app/themes/dark.json",
                "10: packages/app/icons/* = packages/app/{path}",
                "10: lib/icons/* = packages/app/icons/{name}{ext}",
                "11: packages/other/a.png = packages/app/{path}",
                "27: more/* = packages/app/{path}",
                "15: shaders/ink.frag = packages/app/{path}",
                "19: fonts/Inter.ttf = packages/app/{path}",
                "20: fonts/Inter-Bold.ttf = packages/app/{path}",
            ],
            ProjectExtracts.Items(Read("pubspec.yaml", $"name: app\n{Flutter}").Items));

        Assert.Equal(["3: a.png", "4: packages/app/b.png"], ProjectExtracts.Items(Read("pubspec.yaml", "flutter:\n  assets:\n    - a.png\n    - packages/app/b.png\n").Items));
        Assert.Equal(["2: a.png"], ProjectExtracts.Items(Read("pubspec.yaml", "name: '{app}'\nflutter: {assets: [a.png]}\n").Items));
        Assert.Null(Read("pubspec.yaml", "name: app\nflutter: [assets]\n").Items);
        Assert.Null(Read("pubspec.yaml", "name: app\nflutter:\n  assets: a.png\n  fonts: [a]\n").Items);
    }

    /// <summary>
    /// What can be no name is none: a package called by a blank or over several lines is named by its file, roots no
    /// address and gives its assets no key, and a dependency so called is no reference. A key longer than any path is
    /// none, and one that only begins as the package's own name does is another's.
    /// </summary>
    [Fact]
    public void WhatCanBeNoName_IsNone_AndAKeyLongerThanAnyPathIsNone()
    {
        foreach (var name in new[] { "' '", "\"a\\nb\"" })
        {
            var text = $"name: {name}\nflutter: {{assets: [a.png]}}\ndependencies:\n  ' ': {{path: ../x}}\n  b: {{path: ../b}}\n";
            var extract = Read("pubspec.yaml", text);

            Assert.Equal("pubspec.yaml", Assert.Single(extract.Nodes).Name);
            Assert.Equal(["b"], extract.References.Select(reference => reference.Name));
            Assert.Empty(extract.AddressRoots);
            Assert.Equal(["2: a.png"], ProjectExtracts.Items(extract.Items));
            Assert.Null(extract.WithDigests(text).Problem("pubspec", 5));
        }

        string[] Keyed(string name, string asset) => ProjectExtracts.Items(Read("pubspec.yaml", $"name: {name}\nflutter: {{assets: [{asset}]}}\n").Items);

        var longest = new string('a', ProjectFiles.LongestPath - "packages//{path}".Length);

        Assert.Equal([$"2: b.png = packages/{longest}/{{path}}"], Keyed(longest, "b.png"));
        Assert.Equal(["2: b.png"], Keyed($"{longest}a", "b.png"));
        Assert.Equal(["2: packages/app_more/b.png = packages/app/{path}"], Keyed("app", "packages/app_more/b.png"));
    }

    private static FileExtract Read(string path, string text) => new PubspecExtractor().Extract(new CodeFileInput(path, text));
}
