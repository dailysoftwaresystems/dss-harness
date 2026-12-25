using DssHarness.Core.Codebase.Pytest;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The folders of a project its configuration has modules looked for in, from its own: what is outside it is the checker's own to look in.</summary>
internal static class PythonRoots
{
    /// <summary>What mypy reads as the folder of its configuration's file, in a path of it.</summary>
    private static readonly string[] Beside = ["$MYPY_CONFIG_FILE_DIR", "${MYPY_CONFIG_FILE_DIR}"];

    /// <summary>The folders mypy's <c>mypy_path</c> names in the configuration <paramref name="text"/> of the file named <paramref name="file"/>, in its order.</summary>
    /// <param name="file">The file's name.</param>
    /// <param name="text">What it holds.</param>
    public static IReadOnlyList<string> OfMypy(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var (entries, keys) = PytestConfiguration.IniForm(file) ? (PytestConfiguration.Ini(lines, []), (string[])["mypy", "mypy_path"]) : (PytestConfiguration.Toml(lines, 3, [], []), ["tool", "mypy", "mypy_path"]);

        return [.. entries.Where(entry => entry.Path.SequenceEqual(keys, StringComparer.Ordinal)).SelectMany(entry => entry.Value.Split([',', ':', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(folder => Beside.FirstOrDefault(written => folder.StartsWith(written, StringComparison.Ordinal)) is { } written ? $".{folder[written.Length..]}" : folder)
            .Select(Within).OfType<string>()];
    }

    /// <summary>The folder <paramref name="written"/> names from the project's own, with forward separators, empty for that; null where it names one outside it.</summary>
    /// <param name="written">The folder as a configuration writes it.</param>
    public static string? Within(string written)
    {
        ArgumentNullException.ThrowIfNull(written);

        if (written.StartsWith('/') || written.StartsWith('\\') || written.StartsWith('~') || written.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        var names = new List<string>();

        foreach (var name in CodeGraphIds.Slashed(written).Split('/', StringSplitOptions.RemoveEmptyEntries).Where(name => name != "."))
        {
            if (name != "..")
            {
                names.Add(name);
            }
            else if (names.Count == 0)
            {
                return null;
            }
            else
            {
                names.RemoveAt(names.Count - 1);
            }
        }

        return string.Join('/', names);
    }
}
