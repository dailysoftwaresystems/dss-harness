using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Dart package's <c>pubspec.yaml</c>: one <c>project</c> node over the whole file, named by the package's <c>name</c> -
/// its header the line that names it, its summary the first sentence of its <c>description</c> - with a
/// <c>projectReference</c> to each package it depends on by a <c>path:</c>, by that package's name, and the address root
/// that gives Dart's imports their meaning: <c>package:&lt;name&gt;/</c> is the <c>lib/</c> directory beside it. What the
/// package is built and tested with by names of the tools' own are its imports (<see cref="ProjectFiles"/>); the assets,
/// fonts and shaders its <c>flutter</c> section bundles are what it takes in, each under the key another package's code
/// finds it by. The file is read through the repository's YAML reader; where it is no mapping of keys, the line it stops
/// at is marked dynamic.
/// </summary>
public sealed class PubspecExtractor : ICodeGraphExtractor
{
    /// <summary>What a pubspec is held to before it is read into nodes: no alias; it is read however deep it nests.</summary>
    private static readonly YamlRules Rules = new(NoAlias: "a pubspec writes each entry out, so what it says is what it reads");

    /// <summary>The sections that name a package's dependencies.</summary>
    private static readonly string[] Sections = ["dependencies", "dev_dependencies", "dependency_overrides"];

    /// <summary>
    /// What Dart's and Flutter's own tools look for in a package's directory alone, as their documentation says: the
    /// configuration of its tests, of its code generation and of its localization, what Flutter runs the tests of each
    /// directory through, and the hooks a build runs.
    /// </summary>
    private static readonly string[] Beside =
    [
        "dart_test.yaml", "build.yaml", "l10n.yaml", "flutter_test_config.dart", "test/flutter_test_config.dart", "integration_test/flutter_test_config.dart",
        "hook/build.dart", "hook/link.dart",
    ];

    /// <summary>What is looked for there and in each directory above it: what pub resolved, and is told to resolve otherwise, which a workspace's packages share at its root, and the version of Flutter FVM runs.</summary>
    private static readonly string[] Above = ["pubspec.lock", "pubspec_overrides.yaml", ".fvmrc", ".fvm/fvm_config.json"];

    /// <summary>The directory the key of another package's asset is in, by its package's name.</summary>
    private const string Packages = "packages";

    /// <summary>The kind of the mark of the line a pubspec that is no mapping of keys stops at, the sign of the limit of its help that says so (<see cref="CodeGraphLimit.Signs"/>).</summary>
    internal const string NotAMapping = "no-mapping";

    /// <inheritdoc/>
    public string Language => "pubspec";

    /// <inheritdoc/>
    public int Version => 4;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new("pubspec.yaml")], []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Dart packages (pubspec.yaml): a project node for each, named by its name, its summary from its description, a projectReference to each package it depends on by a path: that the repository holds, and the address root package:<name>/ its lib/ directory is. What a package is built and tested with by names of the tools' own it imports: dart_test.yaml, build.yaml, l10n.yaml, hook/build.dart, hook/link.dart, and the flutter_test_config.dart in its directory, its test/ and its integration_test/, all beside it; pubspec.lock, pubspec_overrides.yaml and FVM's configuration there and in each directory above it. What its flutter section's assets, fonts, shaders and deferred components name it takes in, whatever the flavor - an entry that ends with / the files directly in that directory - each under the key another package's code finds it by, packages/<name>/ and its path",
        [
            ("asset-variants", "an asset's variants, which Flutter finds by the directories beside it (assets/2.0x/logo.png for assets/logo.png), and an asset of another package that an entry names by packages/ and that package's name"),
            ("generated-code", "what generated code is made of, but the translations l10n.yaml names: each .arb file of its arb-dir is read by the Dart file flutter gen-l10n writes of that language, and the template by each that lacks a message of it, where the repository holds those files; with no l10n.yaml, or where git ignores what is written, a change of a translation chooses no test"),
            ("other-configurations", "a flutter_test_config.dart in a directory further down, a configuration under a name no tool looks for, what one takes in by an include, and analysis_options.yaml, which only says how code is written and checked"),
            ("hosted-packages", "a dependency from a package host, from git or from an SDK: no project of the repository"),
            ("workspaces", "a workspace's members (workspace:), and resolution: workspace: what a root pubspec lists is not read as references"),
            new CodeGraphLimit("non-mapping-files", "a file that is no mapping of keys - one that does not parse, holds an alias, is empty or holds several documents: nothing in it is read, the line it stops at marked dynamic; a file is read however deep it nests") { Signs = [NotAMapping] },
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Yaml(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var id = $"{Language}:{input.Path}";
        var root = YamlReading.Load(input.Text.Reader(), "a pubspec is one document", Rules, out var stop);
        var name = root is not null ? ProjectFiles.Name(Value(root, "name")) : null;
        var references = new List<ExtractReference>();
        var files = new ProjectFiles(input.Path, lines.Count);

        // What the key of each of the package's assets begins with, and the template of each key, once for all of them. A
        // brace of its own would be read as the beginning of a part to fill.
        var own = name is null || name.Contains('{', StringComparison.Ordinal) ? null : ProjectFiles.Join(Packages, name);
        var found = own is null ? null : ProjectFiles.Join(own, "{path}");

        foreach (var asset in Bundled(Child(root, "flutter")))
        {
            Bundle(asset, own, found, Line(asset, lines.Count), files);
        }

        files.Find(Beside, Above);

        foreach (var section in Sections)
        {
            if (root is null || !root.Children.TryGetValue(new YamlScalarNode(section), out var listed) || listed is not YamlMappingNode dependencies)
            {
                continue;
            }

            foreach (var (key, value) in dependencies.Children)
            {
                if (ProjectFiles.Name(YamlReading.ScalarOf(key)) is { } package && value is YamlMappingNode source && Value(source, "path") is not null)
                {
                    references.Add(new ExtractReference(id, CodeEdgeKinds.ProjectReference, package, Line(key, lines.Count)));
                }
            }
        }

        var header = root is not null && root.Children.Keys.FirstOrDefault(key => YamlReading.ScalarOf(key) == "name") is { } nameKey
            ? ExtractText.Signature(ExtractText.Flat(lines[Line(nameKey, lines.Count) - 1]))
            : CodeGraphIds.FileName(input.Path);

        var node = new ExtractNode(id, CodeNodeKinds.Project, name ?? CodeGraphIds.FileName(input.Path), input.Path, 1, Math.Max(lines.Count, 1), header.Length > 0 ? header : CodeGraphIds.FileName(input.Path))
        {
            Summary = root is not null && Value(root, "description") is { } description && ExtractText.Flat(description) is { Length: > 0 } flat ? ExtractText.Summary(flat) : null,
        };

        return new FileExtract([node])
        {
            References = references,
            Imports = files.Imports,
            AddressRoots = name is not null ? [new ExtractAddressRoot($"package:{name}/", "lib")] : [],
            Dynamic = stop is null ? [] : [new ExtractDynamic(FileExtract.LineWithin(stop.Line, lines.Count), ExtractText.Whole($"the file stops reading here: {stop.Why}"), NotAMapping) { Unread = true }],
            Items = files.Items,
        };
    }

    /// <summary>
    /// The path of each asset, shader and font <paramref name="flutter"/>, a pubspec's section, bundles, in that order: an
    /// asset's and a shader's entry or its <c>path</c>, a deferred component's assets after the rest, and the
    /// <c>asset</c> of each font of a family.
    /// </summary>
    private static IEnumerable<YamlNode> Bundled(YamlNode? flutter)
        => Listed(Child(flutter, "assets"))
            .Concat(Listed(Child(flutter, "deferred-components")).SelectMany(component => Listed(Child(component, "assets"))))
            .Concat(Listed(Child(flutter, "shaders")))
            .Select(entry => entry is YamlMappingNode ? Child(entry, "path") : entry)
            .Concat(Listed(Child(flutter, "fonts")).SelectMany(family => Listed(Child(family, "fonts"))).Select(font => Child(font, "asset")))
            .OfType<YamlNode>();

    /// <summary>
    /// Takes in what <paramref name="asset"/>, written on <paramref name="line"/>, names: from the package's directory,
    /// under the key code of another package finds it by, as the template <paramref name="found"/> says it - <c>packages/</c>
    /// with the package's name, which <paramref name="own"/> is, and its path - and, where it is written as that key
    /// itself, below <c>lib/</c>, where what a package gives others stands. One that ends with <c>/</c> is the files
    /// directly in that directory.
    /// </summary>
    private static void Bundle(YamlNode asset, string? own, string? found, int line, ProjectFiles files)
    {
        if (YamlReading.ScalarOf(asset) is not { Length: > 0 } scalar)
        {
            return;
        }

        static string Files(string path) => path.EndsWith('/') ? $"{path}*" : path;

        var written = ExtractText.Whole(scalar);

        files.Take([Files(written)], line, embedded: found);

        if (own is not null && written.StartsWith(own, StringComparison.Ordinal) && written.AsSpan(own.Length) is ['/', ..] && !written.Contains('{', StringComparison.Ordinal))
        {
            files.Take([Files($"lib{written[own.Length..]}")], line, embedded: written.EndsWith('/') ? $"{written}{{name}}{{ext}}" : written);
        }
    }

    /// <summary>What <paramref name="node"/> holds under <paramref name="key"/>; <see langword="null"/> where it is no mapping that has it.</summary>
    private static YamlNode? Child(YamlNode? node, string key)
        => node is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    /// <summary>The entries of <paramref name="node"/>; none where it is no list.</summary>
    private static IEnumerable<YamlNode> Listed(YamlNode? node) => node is YamlSequenceNode list ? list.Children : [];

    /// <summary>The scalar <paramref name="mapping"/> holds under <paramref name="key"/>, where it holds one that is not empty.</summary>
    private static string? Value(YamlMappingNode mapping, string key)
        => Child(mapping, key) is { } value && YamlReading.ScalarOf(value) is { Length: > 0 } scalar ? scalar : null;

    /// <summary>The line <paramref name="node"/> begins on, within the file's <paramref name="lineCount"/> lines.</summary>
    private static int Line(YamlNode node, int lineCount) => FileExtract.LineWithin((int)Math.Min(node.Start.Line, int.MaxValue), lineCount);
}
