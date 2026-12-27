using DssHarness.Core.Codebase.Pytest;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The type checkers of Python a project's references are bound by.</summary>
internal enum PythonChecker
{
    /// <summary>mypy.</summary>
    Mypy,

    /// <summary>pyright.</summary>
    Pyright,
}

/// <summary>A folder of the tree whose files configure a type checker of Python, or the tree's root where none does.</summary>
/// <param name="Folder">The folder, from the tree's root with forward separators; empty for the root.</param>
/// <param name="Mypy">The file of the folder mypy takes its configuration from, by its path from the tree's root; null where none is.</param>
/// <param name="Pyright">The file of the folder pyright takes its configuration from, by its path from the tree's root; null where none is.</param>
internal sealed record PythonProject(string Folder, string? Mypy, string? Pyright);

/// <summary>
/// Which files of a tree configure a type checker of Python, and so which folder is a project of one: mypy's - the first of a
/// folder's <c>mypy.ini</c>, <c>.mypy.ini</c>, <c>pyproject.toml</c> with a <c>[tool.mypy]</c> table and <c>setup.cfg</c> with a
/// <c>[mypy]</c> section, in the order mypy looks for them - and pyright's, a <c>pyrightconfig.json</c>, else a
/// <c>pyproject.toml</c> with a <c>[tool.pyright]</c> table, as pyright looks for them. A file is of the project of the nearest
/// folder at or above it that configures one, and of the tree's root where none does.
/// </summary>
internal static class PythonCheckers
{
    /// <summary>The files mypy takes its configuration from, in the order it takes the first of one folder that holds its section.</summary>
    private static readonly string[] MypyFiles = ["mypy.ini", ".mypy.ini", Pyproject, SetupCfg];

    /// <summary>The files pyright takes its configuration from, in the order it takes the first of one folder.</summary>
    private static readonly string[] PyrightFiles = ["pyrightconfig.json", Pyproject];

    private const string Pyproject = "pyproject.toml";

    private const string SetupCfg = "setup.cfg";

    /// <summary>Whether the file at <paramref name="path"/> may configure a type checker, by its name: what <see cref="Projects"/> reads the text of.</summary>
    /// <param name="path">The file's path from the tree's root.</param>
    public static bool MayConfigure(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = path[(path.LastIndexOf('/') + 1)..];
        return MypyFiles.Contains(name, StringComparer.Ordinal) || PyrightFiles.Contains(name, StringComparer.Ordinal);
    }

    /// <summary>
    /// The projects of a tree, by their folders in ordinal order: each folder that configures a checker, and the root always. A
    /// step a file given.
    /// </summary>
    /// <param name="files">Each file of the tree that may configure one (<see cref="MayConfigure"/>), by its path from the root, with its text.</param>
    public static IReadOnlyList<PythonProject> Projects(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var projects = new SortedDictionary<string, PythonProject>(StringComparer.Ordinal) { [string.Empty] = new(string.Empty, null, null) };

        foreach (var folder in files.Keys.Select(FolderOf).Distinct(StringComparer.Ordinal))
        {
            Work.Step();
            var mypy = First(MypyFiles, folder, ConfiguresMypy);
            var pyright = First(PyrightFiles, folder, ConfiguresPyright);

            if (mypy is not null || pyright is not null)
            {
                projects[folder] = new(folder, mypy, pyright);
            }
        }

        return [.. projects.Values];

        string? First(string[] names, string folder, Func<string, string, bool> configures)
            => names.Select(name => folder.Length == 0 ? name : $"{folder}/{name}")
                .FirstOrDefault(path => files.TryGetValue(path, out var text) && configures(path[(path.LastIndexOf('/') + 1)..], text));
    }

    /// <summary>The project the file at <paramref name="path"/> is of, by the folders of <paramref name="projects"/>: the nearest at or above it. A step a folder above the file.</summary>
    /// <param name="projects">The projects of the tree, by their folders, the root's among them (<see cref="Projects"/>).</param>
    /// <param name="path">The file's path from the root.</param>
    public static PythonProject ProjectOf(IReadOnlyDictionary<string, PythonProject> projects, string path)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(path);

        for (var folder = FolderOf(path); ; folder = FolderOf(folder))
        {
            Work.Step();

            if (projects.TryGetValue(folder, out var project))
            {
                return project;
            }

            if (folder.Length == 0)
            {
                throw new ArgumentException("the projects of a tree hold its root's", nameof(projects));
            }
        }
    }

    /// <summary>The folder of <paramref name="path"/>; empty for a path at the root.</summary>
    private static string FolderOf(string path) => path.LastIndexOf('/') is var at and >= 0 ? path[..at] : string.Empty;

    /// <summary>Whether the file named <paramref name="name"/> holding <paramref name="text"/> is one mypy takes: its own two always, whatever they hold, any other by its table or its section.</summary>
    private static bool ConfiguresMypy(string name, string text)
        => name switch
        {
            Pyproject => Holds(text, "tool", "mypy"),
            SetupCfg => Sections(text).Contains("mypy", StringComparer.Ordinal),
            _ => true,
        };

    /// <summary>Whether the file named <paramref name="name"/> holding <paramref name="text"/> is one pyright takes: its own file always, a pyproject.toml by its table.</summary>
    private static bool ConfiguresPyright(string name, string text) => name != Pyproject || Holds(text, "tool", "pyright");

    /// <summary>Whether a TOML text heads or sets anything under the keys <paramref name="table"/>.</summary>
    private static bool Holds(string text, params string[] table)
    {
        var written = new List<IReadOnlyList<string>>();
        _ = PytestConfiguration.Toml(Lines(text), table.Length + 1, [], written);
        return written.Exists(keys => keys.Count >= table.Length && keys.Take(table.Length).SequenceEqual(table, StringComparer.Ordinal));
    }

    /// <summary>The sections an INI text heads.</summary>
    private static IEnumerable<string> Sections(string text)
    {
        var written = new List<IReadOnlyList<string>>();
        _ = PytestConfiguration.Ini(Lines(text), written);
        return written.Where(keys => keys.Count > 0).Select(keys => keys[0]);
    }

    private static string[] Lines(string text) => text.ReplaceLineEndings("\n").Split('\n');
}
