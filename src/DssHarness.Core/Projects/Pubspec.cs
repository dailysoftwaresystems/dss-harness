using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Projects;

/// <summary>
/// A Dart package's <c>pubspec.yaml</c>, read by the one reader of it: what <c>init</c> and a leg's build ask of it, and what
/// the codebase graph makes its nodes of.
/// </summary>
internal static class Pubspec
{
    /// <summary>The file's name, in a package's own directory.</summary>
    internal const string FileName = "pubspec.yaml";

    /// <summary>The sections that name a package's dependencies.</summary>
    internal static readonly IReadOnlyList<string> Sections = ["dependencies", "dev_dependencies", "dependency_overrides"];

    /// <summary>The section that says what a package's Flutter app bundles, the Flutter SDK's name, and the environment's entry that says which Flutter it needs.</summary>
    internal const string Flutter = "flutter";

    /// <summary>What the file <paramref name="text"/> reads holds; <see langword="null"/> where it is no mapping of keys, <paramref name="stop"/> saying where and why.</summary>
    /// <param name="text">A reader of the file's contents.</param>
    /// <param name="rules">What the text is held to before it is read, or <see langword="null"/>.</param>
    /// <param name="stop">Where and why it is no such file; <see langword="null"/> where it is one.</param>
    internal static YamlMappingNode? Load(TextReader text, YamlRules? rules, out YamlStop? stop) => YamlReading.Load(text, "a pubspec is one document", rules, out stop);

    /// <summary>
    /// Whether the package whose file holds <paramref name="text"/> takes the Flutter SDK: a dependency of any section is from
    /// it (<c>sdk: flutter</c>), or its <c>environment</c> says which Flutter it needs. One that does is run by <c>flutter</c>
    /// alone. False of a file that is no mapping of keys, which pub refuses too.
    /// </summary>
    /// <param name="text">The file's contents.</param>
    internal static bool TakesFlutter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var root = Load(new StringReader(text), null, out _);

        return Child(Child(root, "environment"), Flutter) is not null
            || Sections.Any(section => Child(root, section) is YamlMappingNode dependencies
                && dependencies.Children.Values.OfType<YamlMappingNode>().Any(source => Value(source, "sdk") == Flutter));
    }

    /// <summary>What <paramref name="node"/> holds under <paramref name="key"/>; <see langword="null"/> where it is no mapping that has it.</summary>
    internal static YamlNode? Child(YamlNode? node, string key)
        => node is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    /// <summary>The scalar <paramref name="mapping"/> holds under <paramref name="key"/>, where it holds one that is not empty.</summary>
    internal static string? Value(YamlMappingNode mapping, string key)
        => Child(mapping, key) is { } value && YamlReading.ScalarOf(value) is { Length: > 0 } scalar ? scalar : null;
}
