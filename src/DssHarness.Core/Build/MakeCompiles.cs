using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// What the compiles of a build that CMake generates makefiles for read, and what all its steps make, as what is kept
/// beside them says.
/// </summary>
/// <remarks>
/// <para>
/// Each target's <c>DependInfo.cmake</c> names what its steps make: from the top of the build, with the file each compiler,
/// or a command that says what it read, writes that to; or whole, for those whose sources CMake looks through itself, as it
/// does an assembler's, a resource compiler's and Fortran's, and before 3.20 every one. Its <c>depend.internal</c> then says
/// what that found: what is made, from the top, and below it each file, whole. What a file that says what was read names
/// is from the directory that holds the target's <c>CMakeFiles</c>, where its compiles run: whole, and one to a line, where
/// cl printed it.
/// </para>
/// <para>
/// What a target's steps run is told of them together: its makefile's commands, and the flags they share. What they make
/// is what its <c>cmake_clean.cmake</c> removes, from where they run, which is the directory two above the target's own;
/// and <c>TargetDirectories.txt</c> says which targets there are, as those there are no more keep their directories.
/// Measured with CMake 4.3.2 over GNU make and NMake, whose makefiles name a directory by its short name where its own has
/// a space. Nothing says what a configure makes: what <c>Makefile.cmake</c> names as made is what the last one wrote, and
/// one that goes on from a cache writes no record of a compiler, nor a file it makes only where there is none.
/// </para>
/// </remarks>
internal static class MakeCompiles
{
    private const string InfoFileName = "DependInfo.cmake";

    private const string RulesFileName = "build.make";

    /// <summary>What CMake calls the file beside its targets' directories that says what the configure is run again for.</summary>
    internal const string ConfiguredFileName = "Makefile.cmake";

    /// <summary>What names what is made with the file that says what its step read, as against what CMake looks through.</summary>
    private const string Told = "DEPENDENCY_FILES";

    private static readonly Regex Sets = LinearRegex.Compile(
        @"set\(CMAKE_DEPENDS_(?<name>DEPENDENCY_FILES|CHECK_\w+)(?<values>(?:\s+""(?:[^""\\]|\\.)*"")*)\s*\)");

    /// <summary>What a target's steps make.</summary>
    private static readonly Regex Makes = LinearRegex.Compile(@"file\(REMOVE_RECURSE(?<values>(?:\s+""(?:[^""\\]|\\.)*"")*)\s*\)");

    /// <summary>What the configure is run again for.</summary>
    private static readonly Regex Reads = LinearRegex.Compile(@"set\(CMAKE_MAKEFILE_DEPENDS(?<values>(?:\s+""(?:[^""\\]|\\.)*"")*)\s*\)");

    private static readonly Regex Values = LinearRegex.Compile(@"""(?<value>(?:[^""\\]|\\.)*)""");

    private static readonly Regex Escaped = LinearRegex.Compile(@"\\(?<character>.)");

    private static readonly Regex LineJoins = LinearRegex.Compile(@"\\\r?\n");

    /// <summary>A name where a makefile lists them: a space in one has a backslash before it.</summary>
    private static readonly Regex Names = LinearRegex.Compile(@"(?:\\ |\S)+");

    /// <summary>Whether <paramref name="generator"/> generates makefiles: for make, or for NMake, or another that reads them.</summary>
    /// <param name="generator">What CMake generated a build with.</param>
    public static bool Generates(string? generator) => generator?.Contains("Makefiles", StringComparison.Ordinal) == true;

    /// <summary>
    /// Every file that the steps of the build in <paramref name="directory"/> make as its makefiles are now, whole, there or
    /// not: none, where nothing has been generated yet.
    /// </summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory that CMake generated makefiles in, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static IReadOnlyList<string> MadeIn(IFileSystem fileSystem, string directory)
    {
        // One that runs something alone, as those that run CMake do, has no directory.
        return [.. TargetsIn(fileSystem, directory).SelectMany(target => Values(Path.Combine(target, "cmake_clean.cmake"))
            .Select(made => SpeltPath.Whole(made, RanIn(target)))
            .OfType<string>())];

        IEnumerable<string> Values(string file)
            => !fileSystem.IsFileOrUnlooked(file) ? []
                : Makes.Match(fileSystem.ReadAllText(file)) is { Success: true } makes ? ValuesIn(makes)
                : throw new IOException($"'{file}' does not name what is made as it is known to");
    }

    /// <summary>Each step of the build in <paramref name="directory"/>, as its makefiles say it: none, where nothing has been generated yet.</summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory that CMake generated makefiles in, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static IReadOnlyList<BuildStep> StepsIn(IFileSystem fileSystem, string directory)
    {
        var fromTop = IncludeSearch.WholeFrom(Path.TrimEndingDirectorySeparator(SpeltPath.ByName(directory)));
        var steps = TargetsIn(fileSystem, directory)
            .Select(target => Path.Combine(target, RulesFileName))
            .Where(fileSystem.IsFileOrUnlooked)
            .SelectMany(rules => Rules(fileSystem.ReadAllText(rules)))
            .ToList();
        var configured = Path.Combine(directory, CMakeBuilds.OwnDirectoryName, ConfiguredFileName);

        if (fileSystem.IsFileOrUnlooked(configured))
        {
            steps.Add(new(
                [Path.Combine(directory, "Makefile")],
                Whole(Reads.Matches(fileSystem.ReadAllText(configured)).SelectMany(ValuesIn)),
                Configures: true));
        }

        return steps;

        // What names no file there is none of them, as what make itself is told; and so where a variable is set.
        IEnumerable<BuildStep> Rules(string text)
            => Lines(text)
                .Where(line => line[0] is not ('\t' or ' ' or '#') && !line.Contains(" = ", StringComparison.Ordinal))
                .Select(Split)
                .GroupBy(rule => rule.Made, StringComparer.Ordinal)
                .Select(rules => new BuildStep(Whole(NamesIn(rules.Key)), Whole(rules.SelectMany(rule => NamesIn(rule.From))), Configures: false))
                .Where(step => step.Makes.Count > 0);

        IReadOnlyList<string> Whole(IEnumerable<string> names) => [.. names.Select(fromTop).OfType<string>()];
    }

    /// <summary>
    /// The commands that make <paramref name="file"/>, which a custom target of the build in <paramref name="directory"/>
    /// does that has the name before its last hyphen, as ExternalProject's have; <see langword="null"/> where none does.
    /// </summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory that CMake generated makefiles in, whole.</param>
    /// <param name="file">What they make, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static string? RecipeOf(IFileSystem fileSystem, string directory, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        var name = Path.GetFileName(file);
        var kept = name[..Math.Max(0, name.LastIndexOf('-'))] + ".dir";

        return TargetsIn(fileSystem, directory)
            .Where(target => Path.GetFileName(target) == kept)
            .Select(target => Path.Combine(target, RulesFileName))
            .Where(fileSystem.IsFileOrUnlooked)
            .Select(rules => Lines(fileSystem.ReadAllText(rules))
                .SkipWhile(line => line[0] == '\t' || !line.Split(':')[0].EndsWith(name, StringComparison.Ordinal))
                .SkipWhile(line => line[0] != '\t')
                .TakeWhile(line => line[0] == '\t')
                .ToList())
            .Where(recipe => recipe.Count > 0)
            .Select(recipe => string.Join('\n', recipe).Replace("$$", "$", StringComparison.Ordinal))
            .FirstOrDefault();
    }

    /// <summary>Each compile that the makefiles of the build in <paramref name="directory"/> have, and each other step that says what it read.</summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory that CMake generated makefiles in, whole.</param>
    /// <param name="textOf">What a file that the build names holds; <see langword="null"/> where it is not there or cannot be read.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    /// <remarks>
    /// Each target is asked of by its name, and never looked for: no list of what is in a directory goes through a link, and
    /// one can be on the way to it.
    /// </remarks>
    public static IReadOnlyList<CompileRead> In(IFileSystem fileSystem, string directory, Func<string, string?> textOf)
    {
        ArgumentNullException.ThrowIfNull(textOf);

        var fromTop = IncludeSearch.WholeFrom(Path.TrimEndingDirectorySeparator(SpeltPath.ByName(directory)));

        return [.. TargetsIn(fileSystem, directory)
            .Select(target => Path.Combine(target, InfoFileName))
            .Where(fileSystem.IsFileOrUnlooked)
            .SelectMany(Of)];

        IEnumerable<CompileRead> Of(string info)
        {
            var target = Path.GetDirectoryName(info)!;
            var ranIn = RanIn(target);
            var fromRanIn = IncludeSearch.WholeFrom(ranIn);
            var made = Sets.Matches(fileSystem.ReadAllText(info))
                .SelectMany(set => set.Groups["name"].Value == Told
                    ? Rows(set, 4).Select(row => (Output: row[1], Source: row[0], How: row[2], By: row[3]))
                    : Rows(set, 2).Select(row => (Output: row[1], Source: row[0], How: string.Empty, By: string.Empty)))
                .ToList();

            if (made.Count == 0)
            {
                yield break;
            }

            var command = Commands(target);
            var scanned = made.Any(row => row.How.Length == 0) ? Scanned(Path.Combine(target, "depend.internal")) : [];

            foreach (var rows in made.GroupBy(row => row.Output, StringComparer.Ordinal))
            {
                var (output, _, how, by) = rows.First();
                var sources = rows.Where(row => row.Source.Length > 0).Select(row => fromTop(row.Source)).OfType<string>().ToList();
                var whole = fromTop(output);
                IEnumerable<string>? read = how switch
                {
                    "" => whole is null ? null : scanned.GetValueOrDefault(whole),

                    // Its source is always among them, and cl's never.
                    "gcc" or "custom" => fromTop(by) is { } file && textOf(file) is { } says && Listed(says) is { Count: > 0 } names ? names : null,
                    "msvc" => fromTop(by) is { } file && textOf(file) is { } says ? Lines(says) : null,
                    _ => null,
                };

                if (whole is not null)
                {
                    // Beside its source, what it is made with: the header that is compiled once for many.
                    yield return new CompileRead(
                        whole,
                        sources.FirstOrDefault(),
                        read is null ? null : [.. read.Select(fromRanIn).OfType<string>().Concat(sources.Skip(1))],
                        command,
                        ranIn,
                        AsCl: how == "msvc")
                    {
                        Scanned = how.Length == 0,
                    };
                }
            }

            IEnumerable<string[]> Rows(Match set, int size)
            {
                var rows = ValuesIn(set).Chunk(size).ToList();

                return rows.Count == 0 || rows[^1].Length == size
                    ? rows
                    : throw new IOException($"'{info}' does not name what its target makes in rows of {size}");
            }
        }

        // What CMake found that each source it looked through leads to, by what is made of it.
        Dictionary<string, List<string>> Scanned(string file)
        {
            var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            List<string>? of = null;

            foreach (var line in fileSystem.IsFileOrUnlooked(file) ? Lines(fileSystem.ReadAllText(file)).Where(line => line[0] != '#') : [])
            {
                if (line[0] == ' ')
                {
                    of?.Add(line[1..]);
                }
                else if (fromTop(line) is { } output)
                {
                    found[output] = of = [];
                }
            }

            return found;
        }

        // Each command is indented, as is what NMake puts in a file for one; what is not names files, or is for make itself.
        string Commands(string target)
        {
            var flags = Path.Combine(target, "flags.make");

            return string
                .Join('\n', Lines(fileSystem.ReadAllText(Path.Combine(target, RulesFileName)))
                    .Where(line => line[0] is '\t' or ' ')
                    .Concat(fileSystem.IsFileOrUnlooked(flags) ? Lines(fileSystem.ReadAllText(flags)).Where(line => line[0] != '#') : []))
                .Replace("$$", "$", StringComparison.Ordinal);
        }
    }

    /// <summary>The directory of each target of the build in <paramref name="directory"/>, whole: none, where nothing has been generated yet.</summary>
    private static IEnumerable<string> TargetsIn(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var targets = Path.Combine(directory, CMakeBuilds.OwnDirectoryName, CMakeBuilds.TargetsFileName);

        return fileSystem.IsFileOrUnlooked(targets)
            ? Lines(fileSystem.ReadAllText(targets)).Select(target => SpeltPath.WholeOrThrow(target, directory))
            : [];
    }

    /// <summary>
    /// Where the steps of the target whose directory is <paramref name="target"/> run: above the directory that holds it and
    /// the others beside it, which CMake calls by another name where it is told to give each a short one.
    /// </summary>
    private static string RanIn(string target) => SpeltPath.WholeOrThrow("../..", target);

    private static IEnumerable<string> ValuesIn(Match set)
        => Values.Matches(set.Groups["values"].Value).Select(value => Escaped.Replace(value.Groups["value"].Value, "${character}"));

    /// <summary>The names that <paramref name="rules"/>, as a makefile spells them, says something is made from.</summary>
    private static List<string> Listed(string rules)
        => [.. Lines(LineJoins.Replace(rules, " ")).SelectMany(rule => NamesIn(Split(rule).From))];

    private static IEnumerable<string> NamesIn(string listed)
        => Names.Matches(listed).Select(name => name.Value
            .Replace("\\ ", " ", StringComparison.Ordinal)
            .Replace("\\#", "#", StringComparison.Ordinal)
            .Replace("\\:", ":", StringComparison.Ordinal)
            .Replace("$$", "$", StringComparison.Ordinal));

    /// <summary>
    /// What <paramref name="rule"/> says is made, and what from: what comes before its colon and after it, which is none of
    /// a name's, as one that is escaped, or a drive's. All of it is what from, where there is none.
    /// </summary>
    private static (string Made, string From) Split(string rule)
    {
        for (var at = rule.IndexOf(':'); at >= 0; at = rule.IndexOf(':', at + 1))
        {
            var drives = at > 0
                && char.IsAsciiLetter(rule[at - 1])
                && (at == 1 || char.IsWhiteSpace(rule[at - 2]))
                && at + 1 < rule.Length
                && rule[at + 1] is '/' or '\\';

            if (!drives && (at == 0 || rule[at - 1] != '\\'))
            {
                return (rule[..at], rule[(at + 1)..]);
            }
        }

        return (string.Empty, rule);
    }

    private static string[] Lines(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
}
