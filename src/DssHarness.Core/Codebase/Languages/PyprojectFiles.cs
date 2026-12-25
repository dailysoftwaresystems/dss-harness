namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a Python project's <c>pyproject.toml</c> or <c>setup.cfg</c> says of other files, told an entry at a time as each
/// build tool's documentation reads it - setuptools, Poetry, Hatch, Flit and PDM: what the project is built with, and
/// the data and other files it is packed with. Its packages are neither: their code is found by what imports it.
/// </summary>
internal static class PyprojectFiles
{
    /// <summary>The most keys a value that is read, here or by <see cref="PyprojectExtractor"/>, stands under: the path of the custom hook of one of Hatch's targets.</summary>
    public const int MostKeys = 8;

    /// <summary>What says, of a setup.cfg's option, that its value is what the files named after it hold.</summary>
    private const string FromFiles = "file:";

    /// <summary>
    /// What is looked for in a project's own directory, each by its tool's documentation: setuptools' script and what it
    /// packs by, the requirements pip is given, the lock files and the settings of Poetry, PDM, Hatch, Pixi and conda, the
    /// standard lock file, the sessions of nox and tox's own plugin, and the scripts Hatch and PDM build with. A
    /// <c>pyproject.toml</c> and a <c>setup.cfg</c> are each a project of their own.
    /// </summary>
    public static IReadOnlyList<string> Beside { get; } =
    [
        "setup.py", "MANIFEST.in", "requirements.txt", "poetry.lock", "poetry.toml", "pdm.lock", "pdm.toml", "pdm_build.py", "hatch.toml", "hatch_build.py",
        "pixi.toml", "pixi.lock", "environment.yml", "environment.yaml", "pylock.toml", "noxfile.py", "toxfile.py",
    ];

    /// <summary>What is looked for there and in each directory above it: pytest's and tox's configuration, uv's and pipenv's lock files and settings, and Python's version.</summary>
    public static IReadOnlyList<string> Above { get; } =
    [
        "pytest.toml", ".pytest.toml", "pytest.ini", ".pytest.ini", "tox.ini", "tox.toml", "uv.lock", "uv.toml", "Pipfile", "Pipfile.lock", ".python-version",
    ];

    /// <summary>Gathers what a pyproject.toml's string <paramref name="value"/>, under <paramref name="keys"/>, says of other files.</summary>
    /// <param name="keys">The keys it stands under, no more than <see cref="MostKeys"/>.</param>
    /// <param name="value">The string.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="files">Where it is gathered.</param>
    public static void OfToml(IReadOnlyList<string> keys, string value, int line, ProjectFiles files)
    {
        switch (keys)
        {
            // What the project depends on and its version, written in a file of their own - its readme is neither - and
            // the scripts that build it.
            case ["tool", "setuptools", "dynamic", not "readme", "file"] or ["tool", "setuptools", "dynamic", "optional-dependencies", _, "file"]:
            case ["tool", "poetry", "build"] or ["tool", "poetry", "build", "script"]:
            case ["tool", "hatch", "build", "hooks", "custom", "path"] or ["tool", "hatch", "build", "targets", _, "hooks", "custom", "path"]:
            case ["tool", "pdm", "build", "custom-hook"]:
                files.Import([value], line);
                break;

            // Paths and globs from the project's directory, a directory's everything in it.
            case ["tool", "setuptools", "data-files", _]:
            case ["tool", "poetry", "include"] or ["tool", "poetry", "include", "path"]:
            case ["tool", "hatch", "build", "only-include"] or ["tool", "hatch", "build", "targets", _, "only-include"]:
            case ["tool", "flit", "external-data", "directory"] or ["tool", "flit", "sdist", "include"]:
            case ["tool", "pdm", "build", "includes" or "source-includes"]:
            case ["tool", "pdm", "build", "wheel-data", _] or ["tool", "pdm", "build", "wheel-data", _, "path"]:
                files.Take(ProjectFiles.WithContents(Glob(value)), line);
                break;

            case ["tool", "hatch", "build", "include" or "artifacts"] or ["tool", "hatch", "build", "targets", _, "include" or "artifacts"]:
                files.Take(Matched(value), line);
                break;

            case ["tool", "hatch", "build", "force-include", _] or ["tool", "hatch", "build", "targets", _, "force-include", _]:
                Force(keys[^1], value, line, files);
                break;

            case ["tool", "setuptools", "package-data", var package]:
                Data(package, [value], line, files);
                break;
        }
    }

    /// <summary>Gathers what a setup.cfg's <paramref name="option"/> says of other files by <paramref name="value"/>; nothing where an interpolation computes it.</summary>
    /// <param name="section">The section it stands in.</param>
    /// <param name="option">Its name as written: in a section of a package's data, the package's.</param>
    /// <param name="value">Its value whole.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="files">Where it is gathered.</param>
    public static void OfIni(string section, string option, string value, int line, ProjectFiles files)
    {
        const StringSplitOptions Entries = StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries;

        if (value.Contains("%(", StringComparison.Ordinal))
        {
            return;
        }

        // A list is its lines where it is written over several, else its parts between commas.
        var listed = value.Split(value.Contains('\n', StringComparison.Ordinal) ? '\n' : ',', Entries);

        if (section == "options.package_data")
        {
            Data(option, listed, line, files);
        }
        else if (section == "options.data_files")
        {
            files.Take(listed.Select(Glob), line);
        }
        else if (value.StartsWith(FromFiles, StringComparison.Ordinal)
            && (section is "options" or "options.extras_require" || (section == "metadata" && string.Equals(option, "version", StringComparison.OrdinalIgnoreCase))))
        {
            foreach (var file in value[FromFiles.Length..].Split([',', '\n'], Entries))
            {
                files.Import([file], line);
            }
        }
    }

    /// <summary><paramref name="written"/>, a path or a glob with either separator, as a set of files reads one.</summary>
    private static string Glob(string written) => PathText.Glob(CodeGraphIds.Slashed(written));

    /// <summary>
    /// Takes in what <paramref name="patterns"/> name in the directory of <paramref name="package"/> - of every one, where
    /// it is <c>*</c> or empty - wherever below the project's the layout puts it.
    /// </summary>
    private static void Data(string package, IReadOnlyList<string> patterns, int line, ProjectFiles files)
    {
        // Its name is as long as its directory, so a path that is longer than any is told before either is made.
        if (package.Length > ProjectFiles.LongestPath)
        {
            return;
        }

        var directory = package is "" or "*" ? "**" : $"**/{package.Replace('.', '/')}";

        files.Take(patterns.Select(pattern => ProjectFiles.Join(directory, pattern)).OfType<string>().Select(Glob), line);
    }

    /// <summary>
    /// The globs of what <paramref name="pattern"/> matches, as Git reads one of a .gitignore: from the project's
    /// directory where a separator begins it or parts it, at any depth where none does, with everything in a directory it
    /// matches; none for one that excludes.
    /// </summary>
    private static string[] Matched(string pattern)
    {
        var written = CodeGraphIds.Slashed(pattern.Trim());

        return written.StartsWith('!') || PathText.Glob(written) is not { Length: > 0 } glob ? []
            : ProjectFiles.WithContents(written.TrimEnd('/').Contains('/', StringComparison.Ordinal) ? glob : $"**/{glob}");
    }

    /// <summary>
    /// Takes in what Hatch puts at <paramref name="place"/> of what it builds, whatever else it packs: the file
    /// <paramref name="source"/> under that very name, and everything in the directory of that name below it. Which of the
    /// two it is, is told where the files are: a file has nothing below it, and of a directory's files the second is the
    /// last to say where each is.
    /// </summary>
    private static void Force(string source, string place, int line, ProjectFiles files)
    {
        var to = place.Trim('/').Length == 0 ? "." : files.Place(place.Trim('/'))?.Written;

        // A brace of its own would be read as the beginning of a part to fill.
        if (to is null || to.StartsWith("..", StringComparison.Ordinal) || to.Contains('{', StringComparison.Ordinal))
        {
            files.Take([source, $"{source}/**"], line);
            return;
        }

        files.Take([source], line, seen: to == "." ? "{name}{ext}" : to, copies: true);

        if ((to == "." ? "{dir}{name}{ext}" : ProjectFiles.Join(to, "{dir}{name}{ext}")) is { } below)
        {
            files.Take([$"{source}/**"], line, seen: below, copies: true);
        }
    }
}
