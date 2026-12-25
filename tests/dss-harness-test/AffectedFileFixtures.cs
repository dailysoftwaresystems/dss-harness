namespace DssHarness.Tests;

/// <summary>A page that shows a style sheet.</summary>
internal sealed class HtmlAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "html";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.html", "<p>small</p>\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From => ("page.html", "<!doctype html>\n<html>\n<head><link rel=\"stylesheet\" href=\"page.css\"></head>\n<body></body>\n</html>\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("page.css", "p { color: red; }\n");
}

/// <summary>A style sheet that imports another.</summary>
internal sealed class CssAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "css";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.css", ".small { color: red; }\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From => ("site.css", "@import \"base.css\";\n\n.site { color: red; }\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("base.css", ".base { color: blue; }\n");
}

/// <summary>A JSON document that refers to another.</summary>
internal sealed class JsonAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "json";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.json", "{ \"size\": 1 }\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From => ("whole.json", "{ \"part\": { \"$ref\": \"part.json#/size\" } }\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("part.json", "{ \"size\": 1 }\n");
}

/// <summary>A YAML document that includes another.</summary>
internal sealed class YamlAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "yaml";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.yaml", "size: 1\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From => ("whole.yaml", "part: !include part.yaml\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("part.yaml", "size: 1\n");
}

/// <summary>An XML schema that includes another.</summary>
internal sealed class XmlAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "xml";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.xml", "<size>1</size>\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From
        => ("whole.xsd", "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\">\n  <xs:include schemaLocation=\"part.xsd\" />\n</xs:schema>\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("part.xsd", "<xs:schema xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" />\n");
}

/// <summary>A document that links to another.</summary>
internal sealed class MarkdownAffectedFixture : AffectedLinkFixture
{
    /// <inheritdoc/>
    public override string Language => "markdown";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.md", "# Small\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) From => ("guide.md", "# Guide\n\nSee [its notes](notes.md#first).\n");

    /// <inheritdoc/>
    protected override (string Name, string Text) To => ("notes.md", "# Notes\n\n## First\n");

    /// <inheritdoc/>
    protected override string? ToReaches => null;
}

/// <summary>A file of no kind the graph reads the inside of: what reads it is all there is to know of it.</summary>
internal sealed class ListedAffectedFixture : AffectedFixture
{
    /// <inheritdoc/>
    public override string Language => "listed";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("sample.txt", "small\n");
}

/// <summary>A .NET project, with the properties it imports; and a file it copies beside what it builds, and one it embeds.</summary>
internal sealed class MsbuildAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "msbuild";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("Sample.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("build/shared.props", "<Project>\n  <PropertyGroup>\n    <Deterministic>true</Deterministic>\n  </PropertyGroup>\n</Project>\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n"),
        ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n"),
    ];

    /// <inheritdoc/>
    protected override (IReadOnlyList<(string Path, string Text)> Files, IReadOnlyList<AffectedChange> Changes) Other =>
    (
        [
            ("c/C.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <None Include="../shared/copied.txt" Link="seen/here.txt" CopyToOutputDirectory="PreserveNewest" />
                    <EmbeddedResource Include="../shared/texts/**/*" Exclude="../shared/texts/**/*.md" LogicalName="texts/%(RecursiveDir)%(Filename)%(Extension)" />
                  </ItemGroup>
                </Project>
                """),
            ("c/CTests.cs", """
                using System.Linq;

                public class CTests
                {
                    [Fact] public void Copied() { System.IO.File.ReadAllText("seen/here.txt"); }
                    [Fact] public void Embedded() { typeof(CTests).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("texts/")); }
                    [Fact] public void Nothing() { }
                }
                """),
            ("shared/copied.txt", "copied\n"),
            ("shared/texts/first.txt", "first\n"),
            ("shared/texts/more/second.txt", "second\n"),
            ("shared/texts/more/notes.md", "# Notes\n"),
        ],
        [
            new(AffectedBy.Copied, "shared/copied.txt", "c/CTests.cs Copied"),
            new(AffectedBy.Embedded, "shared/texts/first.txt", "c/CTests.cs Embedded"),
            new(AffectedBy.Embedded, "shared/texts/more/second.txt", "c/CTests.cs Embedded"),
            new(AffectedBy.Embedded, "shared/texts/more/notes.md", null),
        ]
    );

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project)
        => ($"{project}.csproj", project == "A"
            ? "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <Import Project=\"../build/shared.props\" />\n</Project>\n"
            : "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/{project}Tests.cs {project}";
}

/// <summary>An npm package, with the configuration its tests' runner finds beside it.</summary>
internal sealed class NpmAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "npm";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("package.json", "{ \"name\": \"sample\" }\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("a/jest.config.js", "module.exports = { verbose: true };\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/a.test.js", "test('a', () => {});\n"),
        ("b/b.test.js", "test('b', () => {});\n"),
    ];

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project) => ("package.json", $$"""{ "name": "package-{{project.ToLowerInvariant()}}" }""" + "\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/{project.ToLowerInvariant()}.test.js {project.ToLowerInvariant()}";
}

/// <summary>A TypeScript project, with the configuration it extends.</summary>
internal sealed class TsconfigAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "tsconfig";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("tsconfig.json", "{ \"compilerOptions\": {} }\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("base.json", "{ \"compilerOptions\": {} }\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/a.test.ts", "test('a', () => {});\n"),
        ("b/b.test.ts", "test('b', () => {});\n"),
    ];

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project) => ("tsconfig.json", project == "A" ? "{ \"extends\": \"../base.json\" }\n" : "{ \"compilerOptions\": {} }\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/{project.ToLowerInvariant()}.test.ts {project.ToLowerInvariant()}";
}

/// <summary>A Composer package, with a file it loads before any of its code runs.</summary>
internal sealed class ComposerAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "composer";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("composer.json", "{ \"name\": \"acme/sample\" }\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("a/helpers.php", "<?php\n\nfunction helps() { return 1; }\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/tests/ATest.php", "<?php\n\nuse PHPUnit\\Framework\\TestCase;\n\nclass ATest extends TestCase { public function testA(): void { } }\n"),
        ("b/tests/BTest.php", "<?php\n\nuse PHPUnit\\Framework\\TestCase;\n\nclass BTest extends TestCase { public function testB(): void { } }\n"),
    ];

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project)
        => ("composer.json", project == "A" ? "{ \"name\": \"acme/a\", \"autoload\": { \"files\": [\"helpers.php\"] } }\n" : "{ \"name\": \"acme/b\" }\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/tests/{project}Test.php test{project}";
}

/// <summary>A Dart package, with the configuration its tests' runner finds beside it.</summary>
internal sealed class PubspecAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "pubspec";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("pubspec.yaml", "name: sample\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("a/dart_test.yaml", "retry: 1\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/test/a_test.dart", "import 'package:test/test.dart';\n\nvoid main() {\n  a();\n}\n"),
        ("b/test/b_test.dart", "import 'package:test/test.dart';\n\nvoid main() {\n  b();\n}\n"),
    ];

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project) => ("pubspec.yaml", $"name: package_{project.ToLowerInvariant()}\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/test/{project.ToLowerInvariant()}_test.dart (file)";
}

/// <summary>A Python project, with the requirements it is installed with.</summary>
internal sealed class PyprojectAffectedFixture : AffectedProjectFixture
{
    /// <inheritdoc/>
    public override string Language => "pyproject";

    /// <inheritdoc/>
    public override (string Name, string Text) Sample => ("pyproject.toml", "[project]\nname = \"sample\"\n");

    /// <inheritdoc/>
    protected override (string Path, string Text) BuiltWith => ("a/requirements.txt", "pytest\n");

    /// <inheritdoc/>
    protected override IReadOnlyList<(string Path, string Text)> Tests =>
    [
        ("a/test_a.py", "def test_a():\n    pass\n"),
        ("b/test_b.py", "def test_b():\n    pass\n"),
    ];

    /// <inheritdoc/>
    protected override (string Name, string Text) Of(string project) => ("pyproject.toml", $"[project]\nname = \"package-{project.ToLowerInvariant()}\"\n");

    /// <inheritdoc/>
    protected override string Test(string project) => $"{project.ToLowerInvariant()}/test_{project.ToLowerInvariant()}.py test_{project.ToLowerInvariant()}";
}
