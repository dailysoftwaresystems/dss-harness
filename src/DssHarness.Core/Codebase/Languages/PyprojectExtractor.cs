using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A Python project's <c>pyproject.toml</c> and <c>setup.cfg</c>: one <c>project</c> node over the whole file, named by the
/// project's name - <c>[project]</c>'s or <c>[tool.poetry]</c>'s in a pyproject.toml, <c>[metadata]</c>'s in a setup.cfg - its
/// header the line that names it; and the roots of the layout the file names in its own words (<see cref="FileExtract.LayoutRoots"/>),
/// each a directory beside the file under which a bare import of Python is looked for: setuptools' <c>package-dir</c> root and
/// <c>packages.find</c>'s <c>where</c>, Poetry's <c>packages</c>' <c>from</c>, the directory of each of Hatch's wheel
/// <c>packages</c>, PDM's <c>package-dir</c>, and pytest's <c>pythonpath</c> - each read as its tool reads it, a string of pytest's
/// paths split into its words and a setup.cfg's <c>where</c> its first entry. What the project is built and tested with are its
/// imports (<see cref="ProjectFiles"/>) - what the tools look for, and what the file says its build reads - and what it says it is
/// packed with besides its packages is what it takes in (<see cref="PyprojectFiles"/>). A value written as anything but a string -
/// or, in a setup.cfg, one an interpolation computes - names nothing. pytest's own configuration - <c>pytest.ini</c>,
/// <c>.pytest.ini</c>, <c>tox.ini</c>, <c>pytest.toml</c>, <c>.pytest.toml</c> - is no project and makes no node: its options are
/// read as a project file's are, by the one owner of them (<see cref="PytestTables"/>), its <c>pythonpath</c> its roots and the
/// modules its options load its imports (<see cref="PytestLoads"/>); and every test below its directory, the root pytest runs
/// them from, runs with it (<see cref="FileExtract.TestsBelow"/>), whatever project holds them, or none - but a <c>testpaths</c>
/// entry outside that directory, which is marked (<see cref="PytestOutside"/>).
/// </summary>
/// <remarks>
/// TOML, and the INI form a setup.cfg, a pytest.ini and a tox.ini are written in, are read a line at a time: a value over several
/// lines - an array, an inline table, a multi-line string, a continued option - is read whole, arrays and tables nested however deep
/// held on a stack of the reading's own; a string's value is TOML's, a multi-line one's among them, and an INI file's options are
/// configparser's. A value
/// whose bracket or string never closes is read to the file's end - a one-line string to its line's - and the line it begins on is
/// marked dynamic. The file is outlined: no key of it is a node and no value a literal, so the sites operation searches it by its
/// text.
/// </remarks>
public sealed class PyprojectExtractor : ICodeGraphExtractor
{
    /// <summary>The keys of a pyproject.toml whose strings are roots of the layout, each by its path of keys.</summary>
    private static readonly string[][] TomlRoots =
    [
        ["tool", "setuptools", "package-dir", ""],
        ["tool", "setuptools", "packages", "find", "where"],
        ["tool", "poetry", "packages", "from"],
        ["tool", "pdm", "build", "package-dir"],
    ];

    /// <summary>The keys of a pyproject.toml whose strings are packages, each in the directory that is a root: Hatch's wheel's.</summary>
    private static readonly string[][] TomlPackages = [["tool", "hatch", "build", "targets", "wheel", "packages"]];

    /// <summary>The keys of a pyproject.toml that name the project.</summary>
    private static readonly string[][] TomlNames = [["project", "name"], ["tool", "poetry", "name"]];

    /// <summary>The kind of the marks the reading makes, the sign of the limit of its help that says them (<see cref="CodeGraphLimit.Signs"/>): a value that never closes.</summary>
    internal const string Unclosed = "unclosed";

    /// <summary>The kind of the marks the reading makes, the sign of the limit of its help that says them: tests pytest collects outside the configuration's directory.</summary>
    internal const string Outside = "tests-outside";

    /// <summary>The kind of the marks the reading makes, the sign of the limit of its help that says them: a naming of pytest's the reader cannot read or apply.</summary>
    internal const string UnreadNaming = "unread-naming";

    /// <summary>
    /// The files pytest takes its configuration from, in the order it takes the first of one directory (<see cref="ExtractSettings.Rank"/>):
    /// each of them where it is pytest's - a pytest.toml and a pytest.ini even where it sets nothing. A file of another name a
    /// workflow's claims give the reader, which pytest takes only where it is handed it, ranks after them all.
    /// </summary>
    private static readonly string[] PytestRanks = ["pytest.toml", ".pytest.toml", "pytest.ini", ".pytest.ini", "pyproject.toml", "tox.ini", "setup.cfg"];

    /// <inheritdoc/>
    public string Language => "pyproject";

    /// <inheritdoc/>
    public int Version => 4;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new(
        [new("pyproject.toml"), new("setup.cfg"), new("pytest.ini"), new(".pytest.ini"), new("tox.ini"), new("pytest.toml"), new(".pytest.toml")],
        []);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public IReadOnlyList<string> Gives { get; } = [PytestNaming.Kind];

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "Python projects (pyproject.toml and setup.cfg), and pytest's own configuration (pytest.ini, .pytest.ini, tox.ini, pytest.toml, .pytest.toml), which is no project and which every test below its directory runs with, whatever project holds them, or none - a change of it, or of what it loads, is a change of those tests: a project node for each project's file, named by its name, and the roots of the layout a file names - setuptools' package-dir root and packages.find's where, a setup.cfg's first entry of it, Poetry's packages' from, the directory of each of Hatch's wheel packages, PDM's package-dir and pytest's pythonpath - in a pyproject.toml's [tool.pytest.ini_options] or [tool.pytest], a pytest.toml's [pytest], a setup.cfg's [tool:pytest] alone, a pytest.ini's, a .pytest.ini's or a tox.ini's [pytest] alone, as pytest reads each by its extension - a string of it split into its words as pytest splits it - each a directory beside the file under which Python's bare imports are looked for. What a project is built and tested with it imports: beside it setup.py, MANIFEST.in, requirements.txt, pylock.toml, noxfile.py, toxfile.py, the lock files and settings of Poetry, PDM, Hatch, Pixi and conda, and hatch_build.py and pdm_build.py; in its directory and each above it pytest's and tox's configuration, the lock files and settings of uv and pipenv, and .python-version; and what it names itself: the files setuptools takes its dynamic version and dependencies from (a setup.cfg's file:), the build scripts of Poetry, Hatch and PDM, and, wherever pytest's options are, the modules pytest loads before any test - a plugin its addopts names with -p, but one -p no: turns off, and pytest-django's settings module (DJANGO_SETTINGS_MODULE, --ds) - each found as Python finds a module, its file or its package's __init__.py, from the file's directory and then under each root of the layout. What pytest collects tests by - python_files, python_classes, python_functions, read as pytest reads them, an empty list no pattern - a configuration of pytest's gives every Python file below its directory: pytest takes the first configuration of its own it finds from where a run starts - of a directory, the first of pytest.toml, .pytest.toml, pytest.ini, .pytest.ini, a pyproject.toml, a tox.ini and a setup.cfg that is pytest's, one that heads pytest's table or section pytest's even where it sets nothing in it - and nothing says where a run starts, so a file is read with every such configuration above it, each whole, and with pytest's defaults where none stands at the tree's root - and a class's methods with every configuration of the tree, since a class of any file may be built on it. What it says it is packed with besides its packages it takes in: setuptools' package-data, below any directory of the package's name, and data-files, Poetry's include, Hatch's include, artifacts, only-include and force-include - the last where it puts each file - Flit's external-data and its sdist's include, and PDM's includes, source-includes and wheel-data",
        [
            ("other-keys", "dependencies, optional dependencies, the build backend, scripts and entry points, and every tool's configuration but the roots, the build's files and what the project is packed with: not read - no key of the file is a node and no value a literal, so the sites operation searches the file by its text"),
            ("computed-roots", "a root a value computes - a setup.cfg's interpolation, a setup.py's code - and a directory package-dir maps one package to, which is no root and not where its package-data is looked for"),
            ("packed-files", "what include-package-data and MANIFEST.in, or a setup.py's code, pack, and what any tool's exclude leaves out"),
            ("other-configurations", "a requirements file of another name than requirements.txt, unless the project's dynamic dependencies name it, and those one takes in with -r; a build backend of the project's own (backend-path); what pytest's options name but those modules and its pythonpath, such as another configuration; a configuration under any other name no tool looks for; and what only checks, formats or measures code, such as Ruff's, mypy's and coverage.py's configurations"),
            new CodeGraphLimit("unread-naming", "a python_files, python_classes or python_functions value the reader cannot read - a quote that never closes, which pytest refuses - and a python_files pattern it cannot match to a path of the tree - one written from a disk's root, or one holding a backslash, a separator on Windows alone: which files and names pytest collects tests by is not told, so the line is marked dynamic, a doubt of every change below the file's projects - of every test where it is in none, which never leaves a test out") { Signs = [UnreadNaming] },
            new CodeGraphLimit("tests-outside", "a testpaths entry that leaves the configuration's directory - by .., or written from the root of the disk: pytest collects tests there that run with what the configuration loads, which the file's place does not tell, so the line is marked dynamic with the folder it names, a doubt met by every change below the file's projects - by every change where it is in none - of the projects of the tests below that folder, and of every test where the graph sees none there or one there is built with none, as outside the tree, which never leaves a test out") { Signs = [Outside] },
            new CodeGraphLimit("unclosed-values", "a value whose bracket or string never closes: the rest of the file is read as that value - a one-line string's, the rest of its line - and the line it begins on is marked dynamic, where it is the rest of the file a doubt of every change below the file's projects - of every test where it is in none, which never leaves a test out - for pytest's options there, which may load any file of them, are not read") { Signs = [Unclosed] },
        ]);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var fileName = CodeGraphIds.FileName(input.Path);
        var claimed = fileName.ToLowerInvariant();

        // A project's file, or one of pytest's own configuration, which is no project: pytest's options are read in either.
        var project = claimed is "pyproject.toml" or "setup.cfg";
        var ini = IniForm(claimed);
        var tables = PytestTables(claimed);
        var dynamic = new List<ExtractDynamic>();
        var keysWritten = new List<IReadOnlyList<string>>();
        var entries = ini ? Ini(lines, keysWritten) : Toml(lines, dynamic, keysWritten);
        var roots = new List<string>();
        var files = new ProjectFiles(input.Path, lines.Count);
        var options = new List<(string Word, int Line)>();

        // pytest takes a pytest.ini or a pytest.toml as its configuration even where it sets nothing, a tox.ini, a pyproject.toml
        // and a setup.cfg where it heads pytest's table or sets anything in it (PytestHolds); a project's file is its project's,
        // whose tests are those below it.
        var pytest = !project && claimed is not "tox.ini";
        var naming = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var stated = new HashSet<string>(StringComparer.Ordinal);
        (string Value, int Line)? name = null;

        foreach (var entry in entries)
        {
            // Cleaned, "/ /" is a blank, which names nothing.
            if (PytestOption(entry.Path, tables) is { } option)
            {
                stated.Add(option);
                roots.AddRange(PytestRoots(option, entry).Where(root => !string.IsNullOrWhiteSpace(root)).Select(root => ExtractText.Whole(root)));

                foreach (var outside in PytestOutside(option, entry))
                {
                    dynamic.Add(new ExtractDynamic(entry.Line, $"the testpaths entry {outside}, outside the configuration's directory, whose tests run with what it loads", Outside)
                    {
                        ProjectWide = true,
                        Folder = OutsideFolder(input.Path, outside),
                    });
                }

                if (!PytestNamed(option, entry, naming))
                {
                    dynamic.Add(new ExtractDynamic(entry.Line, $"a {option} the reader cannot read or apply, so what pytest collects tests by is not told", UnreadNaming) { ProjectWide = true });
                }

                options.AddRange((PytestWords(option, entry) ?? []).Select(word => (word, entry.Line)));
                continue;
            }

            if (!project)
            {
                continue;
            }

            if (ini ? IniName(entry.Path) : TomlNames.Any(names => Is(entry.Path, names)))
            {
                name ??= (entry.Value, entry.Line);
                continue;
            }

            foreach (var root in (ini ? IniRoots(entry.Path, entry.Value) : TomlRoot(entry)).Where(root => !string.IsNullOrWhiteSpace(root)))
            {
                roots.Add(ExtractText.Whole(root));
            }

            if (entry.Option is { } written)
            {
                PyprojectFiles.OfIni(entry.Path[0], written, entry.Value, entry.Line, files);
            }
            else
            {
                PyprojectFiles.OfToml(entry.Path, entry.Value, entry.Line, files);
            }
        }

        // A table of pytest's the file heads, or a key it sets in one, makes it pytest's configuration though it sets no string
        // there - a table that holds nothing, an empty array, a number - and a naming option set to an empty array sets no
        // pattern, which collects nothing by it: not pytest's default.
        foreach (var key in keysWritten)
        {
            if (!PytestHolds(key, claimed, tables))
            {
                continue;
            }

            pytest = true;

            if (PytestOption(key, tables) is { } option && PytestNaming.Settings.Contains(option, StringComparer.Ordinal) && !stated.Contains(option))
            {
                naming[option] = [];
            }
        }

        PytestLoads(options, roots, files);

        if (project)
        {
            files.Find(PyprojectFiles.Beside, PyprojectFiles.Above);
        }

        var id = $"{Language}:{input.Path}";
        var header = name is { } named && named.Line <= lines.Count ? ExtractText.Signature(ExtractText.Flat(lines[named.Line - 1])) : fileName;

        return new FileExtract(project ? [new ExtractNode(id, CodeNodeKinds.Project, ProjectFiles.Name(name?.Value) ?? fileName, input.Path, 1, Math.Max(lines.Count, 1), header.Length > 0 ? header : fileName)] : [])
        {
            LayoutRoots = roots.Count > 0 ? [.. roots.Distinct(StringComparer.Ordinal)] : null,
            Imports = files.Imports,
            Dynamic = dynamic,
            TestsBelow = pytest && !project,
            Gives = pytest ? new ExtractSettings(PytestNaming.Kind, Array.IndexOf(PytestRanks, claimed) is var rank and >= 0 ? rank : PytestRanks.Length, naming) : null,
            Items = files.Items,
        };
    }

    /// <summary>
    /// One string a file sets: the keys it stands under, its value, the line it is written on, whether it is an element of
    /// an array, and - of a setup.cfg's - its option's name as written, which names a package where the option is one's.
    /// </summary>
    private sealed record Entry(IReadOnlyList<string> Path, string Value, int Line, bool Element = false, string? Option = null);

    /// <summary>Whether <paramref name="path"/> is <paramref name="keys"/>.</summary>
    private static bool Is(IReadOnlyList<string> path, string[] keys) => path.SequenceEqual(keys, StringComparer.Ordinal);

    /// <summary>
    /// The roots a pyproject.toml's string <paramref name="entry"/> names: itself, for a root's key, and a package's directory, for a
    /// package's; pytest's <c>pythonpath</c> is pytest's options' own (<see cref="PytestRoots"/>).
    /// </summary>
    private static IEnumerable<string> TomlRoot(Entry entry)
    {
        if (TomlRoots.Any(keys => Is(entry.Path, keys)) && Root(entry.Value) is { } root)
        {
            yield return root;
        }
        else if (TomlPackages.Any(keys => Is(entry.Path, keys)) && Root(entry.Value) is { } package && package.LastIndexOf('/') is var slash and > 0)
        {
            yield return package[..slash];
        }
    }

    /// <summary>Whether the file claimed by <paramref name="claimed"/> (in lower case) is written in the INI form - a .ini's and a .cfg's - and not in TOML.</summary>
    private static bool IniForm(string claimed) => claimed.EndsWith(".ini", StringComparison.Ordinal) || claimed.EndsWith(".cfg", StringComparison.Ordinal);

    /// <summary>
    /// The tables a file pytest reads its options from holds them in, by the name <paramref name="claimed"/> the file is claimed by
    /// (in lower case), each by its keys - an INI file's by its section's name - as pytest's <c>config/findpaths.py</c>
    /// (<c>load_config_dict_from_file</c>) looks for them, by the file's name and extension: a pytest.toml's and a .pytest.toml's
    /// <c>[pytest]</c>, by their names alone; any other TOML file's - a pyproject.toml's, and one of another name a workflow's
    /// claims give the reader, which a run is handed by <c>-c</c> - <c>[tool.pytest.ini_options]</c> and the native
    /// <c>[tool.pytest]</c>, read the pyproject way, never <c>[pytest]</c>; an INI file's - a pytest.ini's, a .pytest.ini's, a
    /// tox.ini's - <c>[pytest]</c> alone, never <c>[tool:pytest]</c>; a .cfg file's - a setup.cfg's - <c>[tool:pytest]</c> alone;
    /// and none of a file of any other extension, of which pytest reads nothing.
    /// </summary>
    private static string[][] PytestTables(string claimed) => claimed switch
    {
        "pytest.toml" or ".pytest.toml" => [["pytest"]],
        _ when claimed.EndsWith(".toml", StringComparison.Ordinal) => [["tool", "pytest", "ini_options"], ["tool", "pytest"]],
        _ when claimed.EndsWith(".cfg", StringComparison.Ordinal) => [["tool:pytest"]],
        _ when claimed.EndsWith(".ini", StringComparison.Ordinal) => [["pytest"]],
        _ => [],
    };

    /// <summary>
    /// The name of pytest's option a value set under the keys <paramref name="path"/> sets, where it stands in one of
    /// <paramref name="tables"/> (<see cref="PytestTables"/>) - an INI file's in lower case, as its reader gives it;
    /// <see langword="null"/> for any other.
    /// </summary>
    private static string? PytestOption(IReadOnlyList<string> path, string[][] tables)
        => tables.Any(table => path.Count == table.Length + 1 && path.Take(table.Length).SequenceEqual(table, StringComparer.Ordinal)) ? path[^1] : null;

    /// <summary>
    /// Whether <paramref name="path"/> - a table or a section the file heads, or the keys of a value it sets - makes the file
    /// <paramref name="claimed"/> pytest's configuration, as pytest 9.2.0's <c>config/findpaths.py</c> takes one: one of
    /// <paramref name="tables"/> (<see cref="PytestTables"/>) - even where it holds nothing - or anything below one; but a
    /// pyproject.toml's bare <c>[tool.pytest]</c>, which pytest takes only where something is set in it.
    /// </summary>
    private static bool PytestHolds(IReadOnlyList<string> path, string claimed, string[][] tables)
        => !(claimed == "pyproject.toml" && path is ["tool", "pytest"])
            && tables.Any(table => path.Count >= table.Length && path.Take(table.Length).SequenceEqual(table, StringComparer.Ordinal));

    /// <summary>
    /// The roots pytest's option <paramref name="option"/> names by <paramref name="entry"/>: of its <c>pythonpath</c>, an element of
    /// an array as written, and one string each word it writes, as pytest splits it (<see cref="ShellWords"/>) - none where a quote
    /// never closes, which pytest refuses; pytest reads its options with no interpolation, so no text is computed.
    /// </summary>
    private static IEnumerable<string> PytestRoots(string option, Entry entry)
        => option == "pythonpath" ? (ArgsWords(entry) ?? []).Select(Root).OfType<string>() : [];

    /// <summary>
    /// Of pytest's option <paramref name="option"/>, where it is its <c>testpaths</c>, each directory <paramref name="entry"/>
    /// names outside the configuration's own - one whose <c>..</c> climbs above it, or one written from the root of a disk -
    /// where pytest collects tests that run with what the configuration loads, as written: an element of an array as
    /// written, and each word a string writes (<see cref="ShellWords"/>). A path inside it, a pattern's among them, is a
    /// place of the tests below it.
    /// </summary>
    private static IEnumerable<string> PytestOutside(string option, Entry entry)
        => option != "testpaths" ? []
            : (ArgsWords(entry) ?? []).Select(path => path.Trim())
                .Where(written => written.Length > 0 && (Rooted(written) || CodeGraphIds.Normalize(written) is null));

    /// <summary>Whether <paramref name="written"/>, a path, is written from the root of a disk: a separator first, or a drive.</summary>
    private static bool Rooted(string written) => written[0] is '/' or '\\' || (written.Length > 1 && written[1] == ':');

    /// <summary>
    /// The folder of the tests a <c>testpaths</c> entry <paramref name="written"/> outside the directory of the configuration at
    /// <paramref name="path"/> names (<see cref="ExtractDynamic.Folder"/>), by its path from the tree's root: one that climbs
    /// out of the tree with its <c>..</c> kept, and one written from a disk's root as written - neither holds a test of the
    /// tree.
    /// </summary>
    private static string OutsideFolder(string path, string written)
        => Rooted(written) ? written
            : CodeGraphIds.Beside(path, written) ?? CodeGraphIds.Clean(CodeGraphIds.In(CodeGraphIds.DirectoryOf(path), written));

    /// <summary>
    /// Keeps in <paramref name="naming"/> the words of pytest's option <paramref name="option"/> where it is one of its naming's
    /// (<see cref="PytestNaming.Settings"/>), as pytest reads them by <paramref name="entry"/> - an element of an array as written,
    /// each word a string writes (<see cref="ShellWords"/>) - after those an earlier element gave; and whether the reader can
    /// apply them: not where a quote never closes, which pytest refuses, nor where a python_files pattern is one it cannot match
    /// to a path of the tree (<see cref="PytestNaming.Unmatchable"/>). True of any other option.
    /// </summary>
    private static bool PytestNamed(string option, Entry entry, Dictionary<string, IReadOnlyList<string>> naming)
    {
        if (!PytestNaming.Settings.Contains(option, StringComparer.Ordinal))
        {
            return true;
        }

        if (ArgsWords(entry) is not { } words)
        {
            return false;
        }

        naming[option] = naming.TryGetValue(option, out var before) ? [.. before, .. words] : words;
        return option != PytestNaming.Files || !words.Any(PytestNaming.Unmatchable);
    }

    /// <summary>
    /// The words of pytest's option <paramref name="option"/>, as pytest reads them by <paramref name="entry"/>: of its
    /// <c>addopts</c>, an element of an array as written, and one string each word it writes (<see cref="ShellWords"/>); of
    /// pytest-django's <c>DJANGO_SETTINGS_MODULE</c>, the <c>--ds</c> option that names the same module; none of any other
    /// option. <see langword="null"/> of an <c>addopts</c> whose quote never closes, which pytest refuses.
    /// </summary>
    private static IEnumerable<string>? PytestWords(string option, Entry entry)
    {
        if (option == "addopts")
        {
            return ArgsWords(entry);
        }

        return string.Equals(option, "DJANGO_SETTINGS_MODULE", StringComparison.OrdinalIgnoreCase) ? [$"--ds={entry.Value.Trim()}"] : [];
    }

    /// <summary>
    /// The words of an option of pytest's of the args kind - its <c>addopts</c>, its <c>testpaths</c>, its <c>pythonpath</c>,
    /// its naming's - as pytest reads them by <paramref name="entry"/>: an element of an array as written, and one string each
    /// word it writes (<see cref="ShellWords"/>); <see langword="null"/> where a quote never closes, which pytest refuses. The
    /// one reading of them.
    /// </summary>
    private static List<string>? ArgsWords(Entry entry) => entry.Element ? [entry.Value] : ShellWords(entry.Value);

    /// <summary>
    /// The words of the option <paramref name="option"/> - its <c>addopts</c>, its <c>testpaths</c> or its <c>norecursedirs</c> -
    /// pytest's configuration in the file <paramref name="path"/> sets, whose lines are <paramref name="lines"/>, in the order it
    /// sets them: read as <see cref="Extract"/> reads its options, in the tables pytest reads by the file's name
    /// (<see cref="PytestTables"/>) - those of a file of any name a run is handed by <c>-c</c> among them - each element of an
    /// array as written, and each word a string writes (<see cref="ArgsWords"/>); none where it sets none, which
    /// <paramref name="set"/> tells from a value of no word - an empty string or an empty array - that it sets all the same.
    /// <see langword="null"/> where a value of the file never closes, or a quote of the option's, which pytest refuses: what it
    /// sets is then not read.
    /// </summary>
    /// <param name="path">The file's path, whose name says how pytest reads it.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="option">The option, as pytest names it.</param>
    /// <param name="set">Whether the file sets the option, whatever it sets it to.</param>
    internal static List<string>? PytestArgs(string path, IReadOnlyList<string> lines, string option, out bool set)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(option);

        var claimed = CodeGraphIds.FileName(path).ToLowerInvariant();
        var tables = PytestTables(claimed);
        var unclosed = new List<ExtractDynamic>();
        var assigned = new List<IReadOnlyList<string>>();
        var words = new List<string>();
        set = false;

        foreach (var entry in IniForm(claimed) ? Ini(lines, assigned) : Toml(lines, unclosed, assigned))
        {
            if (PytestOption(entry.Path, tables) != option)
            {
                continue;
            }

            set = true;

            if (ArgsWords(entry) is not { } written)
            {
                return null;
            }

            words.AddRange(written);
        }

        // An array that holds no string sets its option all the same, as the keys the file assigns say.
        set |= assigned.Any(keys => PytestOption(keys, tables) == option);
        return unclosed.Count > 0 ? null : words;
    }

    /// <summary>
    /// Imports each module pytest's options (<paramref name="words"/>, each with its line) have it load before any test: a
    /// plugin <c>-p</c> names (<c>-p tests.plugin</c>, <c>-ptests.plugin</c>) but one it turns off (<c>no:</c>), and the
    /// settings module pytest-django's <c>--ds</c> names - each a dotted name of Python's, imported as Python finds a module,
    /// its file or its package's <c>__init__.py</c>, from the file's directory and then under each root of the layout
    /// (<paramref name="roots"/>), the first of them the tree holds. A name that is no dotted name of Python's - a plugin
    /// turned off, a value an option computes - names no file of the tree.
    /// </summary>
    private static void PytestLoads(List<(string Word, int Line)> words, List<string> roots, ProjectFiles files)
    {
        for (var at = 0; at < words.Count; at++)
        {
            var (word, line) = words[at];
            string? module = (word is "-p" or "--ds") ? (at + 1 < words.Count ? words[++at].Word : null)
                : word.StartsWith("--ds=", StringComparison.Ordinal) ? word["--ds=".Length..]
                : word.StartsWith("-p", StringComparison.Ordinal) && !word.StartsWith("--", StringComparison.Ordinal) ? word[2..]
                : null;

            // One -p turns off (no:cacheprovider) is no dotted name, nor is a value an option computes.
            if (module is null || !module.Split('.').All(IsIdentifier))
            {
                continue;
            }

            var path = module.Replace('.', '/');
            files.Import(
                roots.Prepend(".").Distinct(StringComparer.Ordinal)
                    .SelectMany(root => new[] { $"{path}.py", $"{path}/__init__.py" }.Select(file => root == "." ? file : ProjectFiles.Join(root, file)))
                    .OfType<string>(),
                line);
        }

        static bool IsIdentifier(string part)
            => part.Length > 0 && (char.IsLetter(part[0]) || part[0] == '_') && part.All(letter => char.IsLetterOrDigit(letter) || letter == '_');
    }

    /// <summary>
    /// The words <paramref name="value"/> writes, as pytest reads a string of paths and of options - Python's <c>shlex.split</c>, which
    /// it splits <c>addopts</c> and <c>PYTEST_ADDOPTS</c> by too: parted by blanks and
    /// line breaks; a run quoted in single or double quotes part of one word, without its quotes, a blank in it its own; a backslash
    /// outside quotes taking the character after it as written, and in double quotes a quote or a backslash after it; no <c>#</c> a
    /// comment. <see langword="null"/> where a quote never closes or a backslash ends the value, which <c>shlex</c> refuses.
    /// </summary>
    internal static List<string>? ShellWords(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var begun = false;
        var quote = '\0';

        for (var at = 0; at < value.Length; at++)
        {
            var c = value[at];

            if (quote == '\'')
            {
                if (c == '\'')
                {
                    quote = '\0';
                }
                else
                {
                    word.Append(c);
                }

                continue;
            }

            if (quote == '"')
            {
                if (c == '"')
                {
                    quote = '\0';
                }
                else if (c == '\\' && at + 1 < value.Length && value[at + 1] is '"' or '\\')
                {
                    word.Append(value[++at]);
                }
                else
                {
                    word.Append(c);
                }

                continue;
            }

            if (c is ' ' or '\t' or '\r' or '\n')
            {
                if (begun)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    begun = false;
                }

                continue;
            }

            begun = true;

            if (c is '\'' or '"')
            {
                quote = c;
            }
            else if (c == '\\')
            {
                if (++at >= value.Length)
                {
                    return null;
                }

                word.Append(value[at]);
            }
            else
            {
                word.Append(c);
            }
        }

        if (quote != '\0')
        {
            return null;
        }

        if (begun)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    /// <summary><paramref name="value"/> as a directory beside the file: its <c>.</c> and <c>..</c> taken out, the file's own directory <c>.</c>; none where it is empty.</summary>
    private static string? Root(string value)
        => value.Trim() is { Length: > 0 } trimmed && trimmed.AsSpan().IndexOfAny('\r', '\n') < 0 ? CodeGraphIds.Clean(trimmed) : null;

    // ---- TOML ----

    /// <summary>
    /// Each string a TOML file sets, by the keys it stands under - its table's, then its own, then an inline table's; an array's
    /// elements each under the array's keys - in the order the file writes them: none under more keys than any value that is
    /// read is (<see cref="Under"/>). A value whose bracket or string never closes is marked on <paramref name="dynamic"/>. The
    /// keys of each table it heads and of each value it sets that closes - a string or not, an empty array among them - are added
    /// to <paramref name="written"/>, in that order too.
    /// </summary>
    private static List<Entry> Toml(IReadOnlyList<string> lines, List<ExtractDynamic> dynamic, List<IReadOnlyList<string>> written)
    {
        var entries = new List<Entry>();
        IReadOnlyList<string>? table = [];

        for (var line = 0; line < lines.Count;)
        {
            var text = lines[line];
            var at = Blank(text, 0);

            if (at >= text.Length || text[at] == '#')
            {
                line++;
                continue;
            }

            if (text[at] == '[')
            {
                // [table] and [[array of tables]]: the keys every key after it stands under.
                var array = at + 1 < text.Length && text[at + 1] == '[';
                table = Under([], Key(text, at + (array ? 2 : 1), ']', out _) ?? []);

                if (table is not null)
                {
                    written.Add(table);
                }

                line++;
                continue;
            }

            if (Key(text, at, '=', out var equal) is not { } key)
            {
                line++;
                continue;
            }

            // A value that never closes is none the file sets whole, and says nothing of what its keys hold.
            var marks = dynamic.Count;
            line = Value(lines, line, equal + 1, Under(table, key), entries, dynamic);

            if (dynamic.Count == marks && Under(table, key) is { } assigned)
            {
                written.Add(assigned);
            }
        }

        return entries;
    }

    /// <summary>
    /// The keys <paramref name="key"/>, written under <paramref name="path"/>, is in all; <see langword="null"/> where they are
    /// more than any value that is read stands under (<see cref="PyprojectFiles.MostKeys"/>), so nothing under them is either,
    /// and they are never copied into each key below them.
    /// </summary>
    private static IReadOnlyList<string>? Under(IReadOnlyList<string>? path, IReadOnlyList<string> key)
        => path is not null && path.Count + key.Count <= PyprojectFiles.MostKeys ? [.. path, .. key] : null;

    /// <summary>
    /// The keys written from <paramref name="at"/> in <paramref name="text"/> to <paramref name="end"/> - bare, or quoted as a basic or
    /// a literal string, joined by dots - and where <paramref name="end"/> stands; none where the keys are not so written.
    /// </summary>
    private static List<string>? Key(string text, int at, char end, out int past)
    {
        var keys = new List<string>();
        past = -1;

        for (at = Blank(text, at); at < text.Length;)
        {
            string key;

            if (text[at] is '"' or '\'')
            {
                if (Quoted(text, at, out var closed) is not { } quoted)
                {
                    return null;
                }

                key = quoted;
                at = closed;
            }
            else
            {
                var start = at;

                while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] is '_' or '-'))
                {
                    at++;
                }

                if (at == start)
                {
                    return null;
                }

                key = text[start..at];
            }

            keys.Add(key);
            at = Blank(text, at);

            if (at < text.Length && text[at] == end)
            {
                past = at;
                return keys;
            }

            if (at >= text.Length || text[at] != '.')
            {
                return null;
            }

            at = Blank(text, at + 1);
        }

        return null;
    }

    /// <summary>One array or inline table a TOML value is inside: the keys of what it holds (<see cref="Under"/>), whether it is a table, and - for a table - the key of the value being read and whether a key is awaited.</summary>
    private sealed class Nest(IReadOnlyList<string>? path, bool table)
    {
        public IReadOnlyList<string>? Path { get; } = path;

        public bool Table { get; } = table;

        public IReadOnlyList<string> Key { get; set; } = [];

        public bool Awaits { get; set; } = table;
    }

    /// <summary>
    /// Reads the value that begins at <paramref name="at"/> on <paramref name="line"/>, set under <paramref name="path"/>
    /// (<see cref="Under"/>): each string it holds added to <paramref name="entries"/> where it has keys that may be read, its arrays
    /// and inline tables on a stack of their own; answers the line after the value.
    /// </summary>
    private static int Value(IReadOnlyList<string> lines, int line, int at, IReadOnlyList<string>? path, List<Entry> entries, List<ExtractDynamic> dynamic)
    {
        void Add(IReadOnlyList<string>? keys, string value, int written, bool element)
        {
            if (keys is not null)
            {
                entries.Add(new Entry(keys, value, written, element));
            }
        }

        var nests = new Stack<Nest>();
        var begins = line;

        while (line < lines.Count)
        {
            var text = lines[line];
            at = Blank(text, at);

            // A line's end, or a comment: the value goes on past it only inside an array or a table.
            if (at >= text.Length || text[at] == '#')
            {
                if (nests.Count == 0)
                {
                    return line + 1;
                }

                line++;
                at = 0;
                continue;
            }

            var top = nests.Count > 0 ? nests.Peek() : null;
            var c = text[at];

            if (top is { Table: true, Awaits: true } && c != '}')
            {
                if (c == ',')
                {
                    at++;
                    continue;
                }

                if (Key(text, at, '=', out var equal) is not { } key)
                {
                    // No key where one is awaited: what stands here is passed over to the table's end.
                    at = text.Length;
                    continue;
                }

                top.Key = key;
                top.Awaits = false;
                at = equal + 1;
                continue;
            }

            var here = top is null ? path : top.Table ? Under(top.Path, top.Key) : top.Path;
            var done = false;

            switch (c)
            {
                case '[':
                    nests.Push(new Nest(here, table: false));
                    at++;
                    break;

                case '{':
                    nests.Push(new Nest(here, table: true));
                    at++;
                    break;

                case ']' or '}':
                    if (nests.Count > 0)
                    {
                        nests.Pop();
                    }

                    at++;
                    done = nests.Count == 0;
                    break;

                case ',':
                    if (top is { Table: true })
                    {
                        top.Awaits = true;
                    }

                    at++;
                    break;

                case '"' or '\'':
                    if (at + 2 < text.Length && text[at + 1] == c && text[at + 2] == c)
                    {
                        // A multi-line string: read to its close however many lines it takes, its value a string as a one-line string's is.
                        var (closes, past, written) = Multiline(lines, line, at + 3, c);

                        if (written is null)
                        {
                            // What follows it is read as it - pytest's options among it, whose modules may be any file of the project.
                            dynamic.Add(new ExtractDynamic(begins + 1, "a string that never closes: the rest of the file is read as it", Unclosed) { Unread = true, ProjectWide = true });
                            return lines.Count;
                        }

                        Add(here, written, line + 1, top is { Table: false });
                        (line, at) = (closes, past);
                        done = nests.Count == 0;
                        break;
                    }

                    if (Quoted(text, at, out var closed) is { } value)
                    {
                        Add(here, value, line + 1, top is { Table: false });
                        at = closed;
                    }
                    else
                    {
                        // A one-line string that never closes on its line, which TOML refuses: the rest of its line read as it.
                        dynamic.Add(new ExtractDynamic(line + 1, "a string that never closes on its line: the rest of the line is read as it", Unclosed) { Unread = true });
                        at = text.Length;
                    }

                    done = nests.Count == 0;
                    break;

                default:
                    // A number, a boolean, a date: no string, and so no root.
                    while (at < text.Length && text[at] is not (',' or ']' or '}' or '#') && !char.IsWhiteSpace(text[at]))
                    {
                        at++;
                    }

                    done = nests.Count == 0;
                    break;
            }

            if (done)
            {
                return line + 1;
            }
        }

        if (nests.Count > 0)
        {
            // What follows it is read as its value - pytest's options among it, whose modules may be any file of the project.
            dynamic.Add(new ExtractDynamic(begins + 1, "a bracket that never closes: the rest of the file is read as its value", Unclosed) { Unread = true, ProjectWide = true });
        }

        return lines.Count;
    }

    /// <summary>
    /// The multi-line string whose quote is <paramref name="quote"/> and whose text begins at <paramref name="at"/> on
    /// <paramref name="line"/>, as TOML reads it: a line break right after its opener none of its value; one or two quotes anywhere in
    /// it its own, the closer the last three of a run of them; a basic one's escapes decoded (<see cref="Escape"/>), and a backslash
    /// that ends a line's text taking every blank and line break after it to the next character; a literal one's text as written.
    /// Answers the line its closer stands on and the place past it, with its value; past the last line, with none, where it never
    /// closes.
    /// </summary>
    private static (int Line, int At, string? Value) Multiline(IReadOnlyList<string> lines, int line, int at, char quote)
    {
        var value = new StringBuilder();
        var first = line;

        // Whether the line break before the line being read is none of the value: the one right after the opener, and those a
        // backslash that ends a line's text takes.
        var opened = at >= lines[line].Length;
        var trimming = false;

        for (; line < lines.Count; line++, at = 0)
        {
            var text = lines[line];

            if (line > first)
            {
                if (!opened && !trimming)
                {
                    value.Append('\n');
                }

                opened = false;
            }

            for (; at < text.Length; at++)
            {
                var c = text[at];

                if (trimming && c is ' ' or '\t')
                {
                    continue;
                }

                trimming = false;

                if (c == quote)
                {
                    var run = 1;

                    while (at + run < text.Length && text[at + run] == quote)
                    {
                        run++;
                    }

                    if (run >= 3)
                    {
                        value.Append(quote, run - 3);
                        return (line, at + run, value.ToString());
                    }

                    value.Append(quote, run);
                    at += run - 1;
                    continue;
                }

                if (quote == '"' && c == '\\')
                {
                    if (Blank(text, at + 1) >= text.Length)
                    {
                        trimming = true;
                        break;
                    }

                    at = Escape(text, at, value);
                    continue;
                }

                value.Append(c);
            }
        }

        return (lines.Count, 0, null);
    }

    /// <summary>
    /// The one-line string that begins with its quote at <paramref name="at"/> in <paramref name="text"/>, as TOML reads it - a basic
    /// one's escapes decoded, a literal one's text as written - and where it ends; none where it never closes on its line.
    /// </summary>
    private static string? Quoted(string text, int at, out int past)
    {
        var quote = text[at];
        var value = new StringBuilder();
        past = -1;

        for (var index = at + 1; index < text.Length; index++)
        {
            var c = text[index];

            if (c == quote)
            {
                past = index + 1;
                return value.ToString();
            }

            if (quote == '"' && c == '\\' && index + 1 < text.Length)
            {
                index = Escape(text, index, value);
                continue;
            }

            value.Append(c);
        }

        return null;
    }

    /// <summary>
    /// Decodes the escape whose backslash is at <paramref name="at"/> in <paramref name="text"/> onto <paramref name="value"/>, as a basic
    /// string's is - one of TOML's short escapes, a code point of two, four or eight hexadecimal digits, and any other character as
    /// itself; answers the place of the last character it took.
    /// </summary>
    private static int Escape(string text, int at, StringBuilder value)
    {
        if (at + 1 >= text.Length)
        {
            value.Append('\\');
            return at;
        }

        var escaped = text[++at];
        var digits = escaped switch { 'x' => 2, 'u' => 4, 'U' => 8, _ => 0 };

        if (digits > 0 && Hex(text, at + 1, digits) is { } code)
        {
            value.Append(char.ConvertFromUtf32(code));
            return at + digits;
        }

        value.Append(escaped switch { 'b' => '\b', 't' => '\t', 'n' => '\n', 'f' => '\f', 'r' => '\r', 'e' => '\u001b', _ => escaped });
        return at;
    }

    /// <summary>The code point the <paramref name="count"/> hexadecimal digits at <paramref name="at"/> write; none where they are not so many digits, or no code point.</summary>
    private static int? Hex(string text, int at, int count)
        => at + count <= text.Length && int.TryParse(text.AsSpan(at, count), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) && code is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF)
            ? code
            : null;

    /// <summary>The first place at or past <paramref name="at"/> in <paramref name="text"/> that holds no blank.</summary>
    private static int Blank(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t')
        {
            at++;
        }

        return at;
    }

    // ---- setup.cfg ----

    /// <summary>
    /// Each option a setup.cfg sets, by its section and its name - the name in lower case and its dashes underscores, as setuptools
    /// reads it - with its value whole, and the line it is written on, as Python's configparser reads one: a line whose text begins
    /// with <c>#</c> or <c>;</c> a comment, and a blank one, neither ending a value; a line indented deeper than the one before it that
    /// continued none continuing its option; a section's header, a line whose text begins with <c>[</c>, its name the text from there
    /// to its last <c>]</c> as written, added to <paramref name="written"/> whether or not it holds an option; an option's name and
    /// its value parted by its first <c>=</c> or <c>:</c>.
    /// </summary>
    private static List<Entry> Ini(IReadOnlyList<string> lines, List<IReadOnlyList<string>> written)
    {
        var entries = new List<Entry>();
        var section = string.Empty;
        string? option = null;
        var value = new StringBuilder();
        var at = 0;

        // How deep the last line that continued no option is indented: a line deeper continues the option it set.
        var indent = 0;

        void Flush()
        {
            if (option is not null)
            {
                entries.Add(new Entry([section, option.ToLowerInvariant().Replace('-', '_')], value.ToString(), at, Option: option));
            }

            option = null;
            value.Clear();
        }

        for (var line = 0; line < lines.Count; line++)
        {
            var text = lines[line];
            var trimmed = text.Trim();

            if (trimmed.Length == 0 || trimmed[0] is '#' or ';')
            {
                continue;
            }

            var level = text.Length - text.TrimStart().Length;

            if (option is not null && level > indent)
            {
                value.Append('\n').Append(trimmed);
                continue;
            }

            Flush();
            indent = level;

            if (trimmed[0] == '[' && trimmed.LastIndexOf(']') is var close and > 1)
            {
                section = trimmed[1..close];
                written.Add([section]);
                continue;
            }

            var separator = trimmed.IndexOfAny(['=', ':']);

            if (separator <= 0)
            {
                continue;
            }

            option = trimmed[..separator].Trim();
            value.Append(trimmed[(separator + 1)..].Trim());
            at = line + 1;
        }

        Flush();
        return entries;
    }

    /// <summary>Whether <paramref name="path"/> is the option that names the project: <c>[metadata]</c>'s <c>name</c>.</summary>
    private static bool IniName(IReadOnlyList<string> path) => path is ["metadata", "name"];

    /// <summary>
    /// The roots a setup.cfg's option under <paramref name="path"/> names by <paramref name="value"/>, each read as the tool that reads it
    /// does: <c>[options]</c>'s <c>package_dir</c> the directory of its entry with no package's name; <c>[options.packages.find]</c>'s
    /// <c>where</c> the first entry of its list - its lines where it is written over several, else its parts between commas - which
    /// setuptools takes as the one directory it looks in; a value an interpolation computes none. <c>[tool:pytest]</c>'s
    /// <c>pythonpath</c> is pytest's options' own (<see cref="PytestRoots"/>).
    /// </summary>
    private static IEnumerable<string> IniRoots(IReadOnlyList<string> path, string value)
    {
        if (value.Contains("%(", StringComparison.Ordinal))
        {
            yield break;
        }

        if (path is ["options", "package_dir"])
        {
            foreach (var entry in value.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (entry.IndexOf('=') is var equal && equal >= 0 && entry[..equal].Trim().Length == 0 && Root(entry[(equal + 1)..]) is { } root)
                {
                    yield return root;
                }
            }
        }
        else if (path is ["options.packages.find", "where"])
        {
            if (value.Split(value.Contains('\n') ? '\n' : ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, ..] && Root(first) is { } root)
            {
                yield return root;
            }
        }
    }
}
