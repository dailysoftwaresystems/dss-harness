using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What Flutter writes of a package's translations, as the package's own <c>l10n.yaml</c> says it (<c>flutter gen-l10n</c>): the directory of the
/// <c>.arb</c> files, the one of them that is the template, and the Dart file made of it, beside which there is one a language. A file made of a language is
/// read of the <c>.arb</c> files whose names say that language, and of the template where those lack a message it holds, whose text Flutter writes in its place. The one
/// file all of them answer for declares the messages and holds no text of theirs. A package with no <c>l10n.yaml</c> says nothing.
/// </summary>
/// <param name="tree">The tree.</param>
/// <param name="fileSystem">Reads the configurations.</param>
internal sealed class DartTranslations(CodeGraphTree tree, IFileSystem fileSystem)
{
    /// <summary>How the name of a file of translations ends.</summary>
    internal const string Extension = ".arb";

    /// <summary>The name of Flutter's own configuration of them.</summary>
    private const string Configuration = "l10n.yaml";

    private const string DartFile = ".dart";

    /// <summary>What one package's configuration says.</summary>
    /// <param name="Order">Its place among the configurations: of two that say one Dart file, the first is taken.</param>
    /// <param name="Written">The path of the file made of the template, without its ending: what one of a language's begins with, before a <c>_</c>.</param>
    /// <param name="Template">The template's path.</param>
    /// <param name="Read">The folder of its files of translations.</param>
    private sealed record Said(int Order, string Written, string Template, string Read);

    /// <summary>What the packages say, by the path each writes, and the files of translations of each folder: of one look at the tree's files.</summary>
    private sealed record Every(IReadOnlyDictionary<string, Said> ByWritten, IReadOnlyDictionary<string, Folder> Folders);

    /// <summary>The files of translations one folder holds.</summary>
    /// <param name="Files">Their paths.</param>
    /// <param name="ByWord">Those whose names hold each word, in order.</param>
    private sealed record Folder(IReadOnlySet<string> Files, ILookup<string, string> ByWord);

    private Every? _every;

    private Every All
    {
        get
        {
            if (_every is null)
            {
                var configurations = new List<string>();
                var translations = new List<string>();

                foreach (var path in Work.Each(tree.Entries.Keys))
                {
                    if (path.EndsWith(Extension, StringComparison.Ordinal))
                    {
                        translations.Add(path);
                    }
                    else if (CodeGraphIds.FileName(path) == Configuration)
                    {
                        configurations.Add(path);
                    }
                }

                var written = new Dictionary<string, Said>(StringComparer.Ordinal);

                foreach (var said in configurations.Order(StringComparer.Ordinal).Select(Read).OfType<Said>())
                {
                    written.TryAdd(said.Written, said);
                }

                _every = new Every(written, translations.Order(StringComparer.Ordinal).GroupBy(CodeGraphIds.DirectoryOf, StringComparer.Ordinal).ToDictionary(folder => folder.Key, FolderOf, StringComparer.Ordinal));
            }

            return _every;
        }
    }

    private static Folder FolderOf(IEnumerable<string> files)
        => new(
            files.ToHashSet(StringComparer.Ordinal),
            files.SelectMany(path => CodeGraphIds.FileName(path)[..^Extension.Length].Split('_').Distinct(StringComparer.Ordinal).Select(word => (Word: word, Path: path))).ToLookup(each => each.Word, each => each.Path, StringComparer.Ordinal));

    /// <summary>Whether the file at <paramref name="path"/> is one Flutter writes of a package's translations.</summary>
    /// <param name="path">A Dart file.</param>
    public bool Writes(string path) => SaidOf(path) is not null;

    /// <summary>The files of translations the file at <paramref name="path"/> is made of, in order; none where it is made of none.</summary>
    /// <param name="path">A Dart file.</param>
    public IReadOnlyList<string> Of(string path) => SaidOf(path) is ({ } said, { } language) ? Read(said, language) : [];

    /// <summary>The configuration that says the file at <paramref name="path"/>, and the language it is of, null of the one all answer for; null where none does. Two looks, however many there are.</summary>
    private (Said Said, string? Language)? SaidOf(string path)
    {
        if (!path.EndsWith(DartFile, StringComparison.Ordinal))
        {
            return null;
        }

        var name = path[..^DartFile.Length];
        var whole = All.ByWritten.GetValueOrDefault(name);
        var cut = name.LastIndexOf('_');
        var of = cut >= 0 && name[(cut + 1)..] is { Length: > 0 } language && language.All(char.IsAsciiLetter) ? All.ByWritten.GetValueOrDefault(name[..cut]) : null;

        return of is not null && (whole is null || of.Order < whole.Order) ? (of, name[(cut + 1)..]) : whole is null ? null : (whole, null);
    }

    /// <summary>The files a language's is made of.</summary>
    private IReadOnlyList<string> Read(Said said, string language)
    {
        if (All.Folders.GetValueOrDefault(said.Read) is not { } folder)
        {
            return [];
        }

        List<string> own = [.. Work.Each(folder.ByWord[language])];

        return own.Contains(said.Template, StringComparer.Ordinal) || !folder.Files.Contains(said.Template) || HoldAll(own, said.Template) ? own : [said.Template, .. own];
    }

    /// <summary>Whether <paramref name="files"/> hold each message of <paramref name="template"/>: a look at their own messages alone, and none where they are too few to.</summary>
    private bool HoldAll(IReadOnlyList<string> files, string template)
    {
        if (MessagesOf(template) is not { } all || files.Select(MessagesOf).ToList() is not { } each || each.Contains(null))
        {
            return false;
        }

        return each.Sum(messages => (long)messages!.Count) >= all.Count && Work.Each(each.SelectMany(messages => messages!)).Where(all.Contains).Distinct(StringComparer.Ordinal).Count() == all.Count;
    }

    private readonly Dictionary<string, IReadOnlySet<string>?> _messages = new(StringComparer.Ordinal);

    /// <summary>The messages the file at <paramref name="path"/> holds; null where it does not read.</summary>
    private IReadOnlySet<string>? MessagesOf(string path)
    {
        if (_messages.TryGetValue(path, out var held))
        {
            return held;
        }

        try
        {
            using var stream = Opened(path);

            if (stream is null)
            {
                return _messages[path] = null;
            }

            var read = JsonDepth.ParseDocument(stream);
            return _messages[path] = read.RootElement.ValueKind != JsonValueKind.Object ? null
                : read.RootElement.EnumerateObject().Select(member => member.Name).Where(name => !name.StartsWith('@')).ToHashSet(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return _messages[path] = null;
        }
    }

    private string Whole(string path) => Path.GetFullPath(Path.Combine(tree.Root, path.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>
    /// The file at <paramref name="path"/>, opened; null where it is not there. An older side of a change is read as the tree stands, which holds no text of what the change took
    /// away: such a file says nothing here - of a configuration, a change of which asks for its package's tests, no translation, and of translations, not that they hold a message.
    /// </summary>
    private Stream? Opened(string path)
    {
        try
        {
            return fileSystem.OpenRead(Whole(path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private Said? Read(string configuration, int order)
    {
        using var stream = Opened(configuration);

        if (stream is null)
        {
            return null;
        }

        using var reading = new StreamReader(stream);
        var written = YamlReading.Load(reading, "l10n.yaml is one document", null, out _);
        var folder = CodeGraphIds.DirectoryOf(configuration);

        // Flutter's own defaults, as its guide says them; what a synthetic package holds is written where no package of the tree is.
        if (written is null || Value("synthetic-package") == "true" || In(folder, Value("arb-dir") ?? "lib/l10n") is not { } read
            || (Value("output-dir") is { } output ? In(folder, output) : read) is not { } into || In(into, Value("output-localization-file") ?? "app_localizations.dart") is not { } file || !file.EndsWith(DartFile, StringComparison.Ordinal))
        {
            return null;
        }

        return new Said(
            order,
            file[..^DartFile.Length],
            CodeGraphIds.In(read, Value("template-arb-file") ?? "app_en.arb"),
            read);

        string? Value(string key) => written.Children.TryGetValue(new YamlScalarNode(key), out var value) && YamlReading.ScalarOf(value) is { Length: > 0 } scalar ? scalar : null;

        static string? In(string folder, string named) => CodeGraphIds.Normalize(CodeGraphIds.In(folder, named));
    }
}
