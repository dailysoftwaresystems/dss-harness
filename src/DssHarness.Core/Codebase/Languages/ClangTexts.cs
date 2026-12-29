using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The texts of files a tree holds no more, laid over it for clang to read: each written beside the tree, where its toolchain reads what it is asked
/// (<see cref="GraphToolchain.AskedIn"/>), and laid by clang's own overlay of files, for only that finds a file that does not stand however an <c>#include</c> spells the way to it, by <c>..</c>
/// from another folder. It goes by the path alone, so a file that stands is never laid: a link in the tree would lead past its text. Taken away once it is disposed.
/// </summary>
/// <param name="files">Writes them.</param>
/// <param name="textOf">The text of a file, by its path from the tree's root.</param>
internal sealed class ClangTexts(IFileSystem files, Func<string, string> textOf) : IDisposable
{
    private static readonly JsonSerializerOptions Json = JsonDepth.Serializer(new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private readonly string _folder = Path.Combine(GraphToolchain.AskedIn(files), $"dssharness-clang-{Guid.NewGuid():N}");

    /// <summary>Where each file's text is written.</summary>
    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);

    private readonly Dictionary<string, string> _laid = new(PathCase.Comparer);

    /// <summary>What has clang read them; none where none is laid.</summary>
    internal IReadOnlyList<string> Options { get; private set; } = [];

    /// <summary><paramref name="laid"/>, each path found in any letter case where the system finds a file so, as clang finds one that is laid.</summary>
    internal static IReadOnlyDictionary<string, string> ByPath(IReadOnlyDictionary<string, string> laid) => laid.ToDictionary(PathCase.Comparer);

    /// <summary>The file laid at each whole path, by its path from the tree's root.</summary>
    internal IReadOnlyDictionary<string, string> Laid => _laid;

    /// <summary>Lays each file of <paramref name="paths"/> at its whole path beside those that are, once at each; <see cref="Options"/> has clang read all of them from then on.</summary>
    internal void Lay(IEnumerable<KeyValuePair<string, string>> paths, CancellationToken cancellationToken)
    {
        var before = _laid.Count;

        foreach (var (at, path) in Work.Each(paths))
        {
            if (!_written.ContainsKey(path))
            {
                files.CreateDirectory(_folder);
                var written = Path.Combine(_folder, _written.Count.ToString(CultureInfo.InvariantCulture));
                files.WriteAllTextUnflushed(written, textOf(path), cancellationToken);
                _written[path] = written;
            }

            _ = _laid.TryAdd(at, path);
        }

        if (_laid.Count == before)
        {
            return;
        }

        // Clang names each by the path it is laid at, and not by where its text is; and finds one in another case where the system does.
        var overlay = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["version"] = 0,
            ["case-sensitive"] = PathCase.Compared == StringComparison.Ordinal ? "true" : "false",
            ["use-external-names"] = "false",
            ["roots"] = _laid.OrderBy(laid => laid.Key, StringComparer.Ordinal).Select(laid => new Dictionary<string, string>(StringComparer.Ordinal) { ["type"] = "file", ["name"] = laid.Key, ["external-contents"] = _written[laid.Value] }).ToList(),
        };
        var file = Path.Combine(_folder, "overlay");
        files.WriteAllTextUnflushed(file, JsonSerializer.Serialize(overlay, Json), cancellationToken);

        // As clang itself takes it, whichever compiler's options the build writes.
        Options = ["-Xclang", "-ivfsoverlay", "-Xclang", file];
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (files.StandsAtNameOrUnlooked(_folder))
        {
            files.DeleteDirectory(_folder);
        }
    }
}
