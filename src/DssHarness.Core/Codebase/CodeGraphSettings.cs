using System.Text;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The settings each file of a tree is read with (<see cref="ExtractSettings"/>): of each kind its implementation takes
/// (<see cref="ICodeGraphExtractor.Takes"/>), those of the nearest directory above the file - its own first - that holds a file
/// giving the kind (<see cref="FileExtract.Gives"/>), of the files there the one of the lowest rank, the first by its path between
/// two of one rank. A tool takes the one configuration it finds first, so the nearest stands in for every one further up, and
/// where it sets none the file is read with none - the tool's defaults. Made once of a tree's extracts, a step a file; asked
/// of a file, a step a directory above it.
/// </summary>
public sealed class CodeGraphSettings
{
    /// <summary>By each directory that holds a file giving settings, the settings of each kind it holds taken there, with that file's path.</summary>
    private readonly Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> _byFolder;

    private CodeGraphSettings(Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>> byFolder) => _byFolder = byFolder;

    /// <summary>Where no file gives any: every file is read with none.</summary>
    public static CodeGraphSettings None { get; } = new(new(StringComparer.Ordinal));

    /// <summary>Whether a file of the tree gives settings.</summary>
    public bool Any => _byFolder.Count > 0;

    /// <summary>The settings <paramref name="files"/> give, each file with its extract where it has one.</summary>
    /// <param name="files">A tree's files, by their paths relative to the tree with forward separators.</param>
    public static CodeGraphSettings Of(IEnumerable<(string Path, FileExtract? Extract)> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var byFolder = new Dictionary<string, Dictionary<string, (string Path, ExtractSettings Settings)>>(StringComparer.Ordinal);

        foreach (var (path, extract) in files)
        {
            Work.Step();

            if (extract?.Gives is not { } gives)
            {
                continue;
            }

            var folder = CodeGraphIds.DirectoryOf(path);

            if (!byFolder.TryGetValue(folder, out var given))
            {
                byFolder[folder] = given = new Dictionary<string, (string Path, ExtractSettings Settings)>(StringComparer.Ordinal);
            }

            if (!given.TryGetValue(gives.Kind, out var other) || gives.Rank < other.Settings.Rank || (gives.Rank == other.Settings.Rank && string.CompareOrdinal(path, other.Path) < 0))
            {
                given[gives.Kind] = (path, gives);
            }
        }

        return byFolder.Count == 0 ? None : new CodeGraphSettings(byFolder);
    }

    /// <summary>
    /// The settings the file at <paramref name="path"/> is read with, of each of <paramref name="kinds"/> in their order: those the
    /// nearest file above it giving the kind gives, where they set any; none of a kind no file above it gives, or whose nearest
    /// giver sets none.
    /// </summary>
    /// <param name="path">A file's path, relative to the tree with forward separators.</param>
    /// <param name="kinds">The kinds its implementation takes.</param>
    public IReadOnlyList<ExtractSettings> For(string path, IReadOnlyList<string> kinds)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kinds);

        if (kinds.Count == 0 || _byFolder.Count == 0)
        {
            return [];
        }

        var found = new List<ExtractSettings>();

        foreach (var kind in kinds)
        {
            for (var at = CodeGraphIds.DirectoryOf(path); ; at = CodeGraphIds.DirectoryOf(at))
            {
                Work.Step();

                if (_byFolder.TryGetValue(at, out var given) && given.TryGetValue(kind, out var nearest))
                {
                    if (nearest.Settings.Values.Count > 0)
                    {
                        found.Add(nearest.Settings);
                    }

                    break;
                }

                if (at.Length == 0)
                {
                    break;
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The digest of <paramref name="settings"/>, the settings a file is read with, which its extract's name holds
    /// (<see cref="CodeGraphIds.ExtractName"/>): of each kind, each setting's name and words, in an order of their own -
    /// <see langword="null"/> where it is read with none, so a file no configuration sets anything for is named as it always was.
    /// </summary>
    /// <param name="settings">What <see cref="For"/> gave.</param>
    public static string? Digest(IReadOnlyList<ExtractSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.Count == 0)
        {
            return null;
        }

        var text = new StringBuilder();

        foreach (var one in settings.OrderBy(given => given.Kind, StringComparer.Ordinal))
        {
            text.Append(one.Kind).Append('\n');

            foreach (var (name, words) in one.Values.OrderBy(value => value.Key, StringComparer.Ordinal))
            {
                text.Append(name);

                foreach (var word in words)
                {
                    text.Append('\0').Append(word);
                }

                text.Append('\n');
            }
        }

        return CodeGraphIds.Sha256(text.ToString());
    }
}
