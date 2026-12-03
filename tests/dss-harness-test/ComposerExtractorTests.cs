using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A Composer package's composer.json, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class ComposerExtractorTests : CodeGraphExtractorContractTests<ComposerExtractor>
{
    private const string App = """
        {
          "name": "acme/app",
          "description": "The application. It bills.",
          "type": "project",
          "repositories": [
            { "type": "path", "url": "packages/billing" }
          ],
          "require": {
            "php": "^8.2",
            "ext-json": "*",
            "acme/billing": "*",
            "laravel/framework": "^11.0"
          },
          "require-dev": {
            "phpunit/phpunit": "^11.0"
          }
        }
        """;

    private const string Billing = """
        {
          "name": "acme/billing",
          "require": { "php": ">=8.1", "lib-curl": "*", "composer-plugin-api": "^2.0" }
        }
        """;

    private const string Tools = """
        {
          "autoload": { "files": ["../billing/composer.json"], "classmap": ["../shared/*/"] },
          "scripts": { "test": ["phpunit -c ci.xml"] }
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("packages/tools/composer.json", Tools)
        {
            Edges = [new("file:packages/tools/composer.json", "file:packages/billing/composer.json", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact)],
        },
        new("composer.json", App)
        {
            Nodes = [new("composer:composer.json", CodeNodeKinds.Project, (1, 17))],
            Edges = [new("composer:composer.json", "composer:packages/billing/composer.json", CodeEdgeKinds.ProjectReference, 11, CodeConfidences.Unique)],
        },
        new("packages/billing/composer.json", Billing)
        {
            Nodes = [new("composer:packages/billing/composer.json", CodeNodeKinds.Project, (1, 4))],
        },

        // A manifest that is no object, so a change of what it says of such a stop is a change of its stored extract.
        new("broken/composer.json", "[\"billing\"]\n"),
    ];

    /// <summary>
    /// A package is a project named by its name, its header the line that names it and its summary its description's first
    /// sentence; each package it requires - in require and require-dev - is a reference to that package by its name, and
    /// PHP's platform - php, an extension, a library, composer's own API - none; it declares no address root.
    /// </summary>
    [Fact]
    public void APackage_IsNamedByItsName_AndReferencesEachPackageItRequires_ThePlatformNone()
    {
        var extract = Read("composer.json", App);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal(("acme/app", "\"name\": \"acme/app\",", "The application."), (node.Name, node.Signature, node.Summary));
        Assert.Equal([("acme/billing", 11), ("laravel/framework", 12), ("phpunit/phpunit", 15)], extract.References.Select(reference => (reference.Name, reference.Line)));
        Assert.All(extract.References, reference => Assert.Equal(CodeEdgeKinds.ProjectReference, reference.Kind));
        Assert.Empty(Read("packages/billing/composer.json", Billing).References);
        Assert.Empty(extract.AddressRoots);
        Assert.Empty(extract.Dynamic);

        var others = Read("composer.json", """
            { "name": "a/b", "replace": { "a/old": "*" }, "provide": { "x/p": "*" }, "conflict": { "x/c": "*" }, "suggest": { "x/s": "why" }, "autoload": { "psr-4": { "A\\": "src/" } } }
            """);

        Assert.Empty(others.References);

        var unnamed = Read("tools/composer.json", """{ "require": { "c/d": "*" }, "require-dev": [] }""");

        Assert.Equal(("composer.json", "composer.json"), (Assert.Single(unnamed.Nodes).Name, unnamed.Nodes[0].Signature));
        Assert.Equal(["c/d"], unnamed.References.Select(reference => reference.Name));
        Assert.Empty(unnamed.Dynamic);
    }

    /// <summary>
    /// A file that is no JSON object is a project named by its file, nothing in it read, the line it stops at marked dynamic - a
    /// doubt of every change below the project, for the files its autoload loads first are not read.
    /// </summary>
    [Fact]
    public void AFileThatIsNoObject_IsAProjectOfItsFileName_NothingReadAndTheLineItStopsAtMarked()
    {
        foreach (var (text, line) in new[] { ("{\n  \"name\": \"a/b\",\n  \"require\": {\n    \"c/d\": 1,,\n", 4), ("[\"name\"]", 1), ("", 1) })
        {
            var extract = Read("composer.json", text);

            Assert.Equal("composer.json", Assert.Single(extract.Nodes).Name);
            Assert.Empty(extract.References);
            var mark = Assert.Single(extract.Dynamic);

            Assert.Equal((line, JsonOutline.NotAnObject, true, true), (mark.Line, mark.Kind, mark.Unread, mark.ProjectWide));
            Assert.Null(extract.Items);
            CodeGraphContract.Signed(new ComposerExtractor(), extract, "composer.json");
        }
    }

    /// <summary>
    /// A package imports what its tools look for, whether it parses or not: beside it what Composer, PHP and the
    /// frameworks' environments are, and there and in each directory above it PHPUnit's and Pest's configuration.
    /// </summary>
    [Fact]
    public void WhatThePackagesToolsLookFor_IsImported_AtEachLevelWhereTheyLookThere()
    {
        string[] beside = ["composer.lock", ".php-version", ".env", ".env.test", ".env.testing"];
        string[] above = ["phpunit.xml", "phpunit.dist.xml", "phpunit.xml.dist", "tests/Pest.php", "tests/Datasets.php", "tests/Expectations.php"];

        ProjectExtracts.Found(new ComposerExtractor(), "composer.json", "{}", beside, above);
        ProjectExtracts.Found(new ComposerExtractor(), "packages/billing/composer.json", "[", beside, above);
    }

    /// <summary>
    /// A package imports the files its autoload loads before any other code, its own and its tests', and the file a script
    /// gives PHP or a runner by an option; it takes in what its autoload finds classes in outside its directory, and
    /// nothing it holds there already. What its <c>bin</c>, <c>extra</c> and <c>archive</c> name is neither.
    /// </summary>
    [Fact]
    public void WhatAnAutoloadLoadsFirst_IsImported_AndTheClassesItFindsOutsideThePackageAreTakenIn()
    {
        const string Text = """
            {
              "autoload": { "files": ["src/helpers.php", "../shared/functions.php"], "psr-4": { "A\\": "src/", "B\\": ["lib", "../b/src/"] }, "exclude-from-classmap": ["../no/"] },
              "autoload-dev": { "files": ["tests/bootstrap.php"],
                "psr-0": { "C_": "../c" },
                "classmap": ["database/", "../d/*/", "../app/in/"] },
              "bin": ["../bin/run"], "extra": { "file": "../extra.php" }, "archive": { "exclude": ["../tests"] },
              "scripts": {
                "test": ["@php vendor/bin/phpunit --configuration=ci.xml", "pest --bootstrap boot.php", "paratest -c para.xml"],
                "lint": "phpstan analyse -c phpstan.neon"
              }
            }
            """;

        Assert.Equal(
            ["8: ci.xml", "8: boot.php", "8: para.xml", "2: src/helpers.php", "2: ../shared/functions.php", "3: tests/bootstrap.php"],
            ProjectExtracts.Written(new ComposerExtractor(), "app/composer.json", Text));
        Assert.Equal(["2: ../b/src, ../b/src/**", "4: ../c, ../c/**", "5: ../d/**"], ProjectExtracts.Items(Read("app/composer.json", Text).Items));
    }

    private static FileExtract Read(string path, string text) => new ComposerExtractor().Extract(new CodeFileInput(path, text));
}
