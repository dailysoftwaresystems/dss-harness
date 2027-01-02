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
/// does an assembler's, a resource compiler's and Fortran's. Its <c>depend.internal</c> then says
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

    /// <summary>A variable a makefile takes the value of.</summary>
    private static readonly Regex Variable = LinearRegex.Compile(@"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)");

    /// <summary>A file of words a command is given, or that says the link it runs.</summary>
    private static readonly Regex Worded = LinearRegex.Compile(@"(?:@|cmake_link_script )""?(?<file>[^\s""@]+\.(?:rsp|txt))""?");

    /// <summary>What make is told by a target it knows itself, as <c>.PHONY</c>, and which makes nothing: a file whose name, or whose directory's, begins with a dot is one a step makes.</summary>
    private static readonly Regex Special = LinearRegex.Compile(@"^\.[A-Z_]+$");

    /// <summary>The library MinGW's makefiles put a program's own objects in to link it by, the whole of it taken in: what the program is made of, which the command lists too, and no library of the build's.</summary>
    private static readonly Regex OwnObjects = LinearRegex.Compile(@"-Wl,--whole-archive ""?[^\s""]+\.dir[\\/]objects\.a""? -Wl,--no-whole-archive");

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
            .SelectMany(rules => RulesIn(fileSystem.ReadAllText(rules)))
            .Select(rule => new BuildStep(Whole(rule.Made), Whole(rule.From), Configures: false))
            .Where(step => step.Makes.Count > 0)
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

        IReadOnlyList<string> Whole(IEnumerable<string> names) => [.. names.Select(fromTop).OfType<string>()];
    }

    /// <summary>
    /// Each step of the build in <paramref name="directory"/> that its makefiles run, as ninja's manifest would say it of the same project (<see cref="CMakeNinjaRule"/>): each path from the top of
    /// the build or whole, and in its command each variable's value and what each file of words it is given holds. What says only how far the build has come is none of a command, nor is a file
    /// CMake keeps beside a target one a step is made of.
    /// </summary>
    /// <param name="fileSystem">Reads what CMake generated.</param>
    /// <param name="directory">A directory that CMake generated makefiles in, whole.</param>
    /// <exception cref="IOException">What CMake generated could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static IReadOnlyList<NinjaEdge> EdgesIn(IFileSystem fileSystem, string directory)
    {
        var top = Path.TrimEndingDirectorySeparator(SpeltPath.ByName(directory));
        var fromTop = IncludeSearch.WholeFrom(top);
        var edges = new List<NinjaEdge>();

        // One command that several targets take what it makes of stands in the makefile of each.
        var seen = new HashSet<(string, string)>();

        foreach (var target in TargetsIn(fileSystem, directory))
        {
            var rules = Path.Combine(target, RulesFileName);

            if (!fileSystem.IsFileOrUnlooked(rules))
            {
                continue;
            }

            var ranIn = RanIn(target);
            var name = Path.GetFileNameWithoutExtension(target);
            var own = PathContainment.Forward(Path.GetRelativePath(top, target));
            var text = LineJoins.Replace(fileSystem.ReadAllText(rules), " ");
            var flags = Path.Combine(target, "flags.make");
            var variables = Lines(text).Concat(fileSystem.IsFileOrUnlooked(flags) ? Lines(fileSystem.ReadAllText(flags)) : [])
                .Where(line => line[0] is not ('\t' or ' ' or '#'))
                .Select(line => line.Split('=', 2))
                .Where(set => set.Length == 2 && set[0].EndsWith(' '))
                .GroupBy(set => set[0].TrimEnd(), StringComparer.Ordinal)
                .ToDictionary(set => set.Key, set => set.Last()[1].Trim(), StringComparer.Ordinal);
            var made = Made(Path.Combine(target, InfoFileName));
            var linked = new HashSet<string>(StringComparer.Ordinal);

            foreach (var rule in RulesIn(text))
            {
                Work.Step();

                if (rule.Made is not [var first, ..] || first[0] == '%' || Special.IsMatch(first) || rule.From is ["cmake_force"] || first == own + "/depend" || first == own + "/clean")
                {
                    continue;
                }

                var output = PathContainment.Forward(first);
                List<string> inputs = [.. Work.Each(rule.From).Where(file => !IsKept(file))];
                var command = CommandOf(rule);
                var how = fromTop(output) is { } whole ? made.GetValueOrDefault(whole) : null;
                var does = command.Length == 0 ? NinjaManifest.PhonyRule
                    : how is { How: not "custom" } ? $"CXX_COMPILER__{name}"
                    : rule.From.Contains($"{own}/{RulesFileName}", StringComparer.Ordinal)
                        ? command.Contains("cmake_clean_target.cmake", StringComparison.Ordinal) ? $"CXX_STATIC_LIBRARY_LINKER__{name}"
                            : rule.Recipe.Any(line => line.Contains(" shared library ", StringComparison.Ordinal) && IsProgress(line)) ? $"CXX_SHARED_LIBRARY_LINKER__{name}"
                            : rule.Recipe.Any(line => line.Contains(" shared module ", StringComparison.Ordinal) && IsProgress(line)) ? $"CXX_MODULE_LIBRARY_LINKER__{name}"
                            : $"CXX_EXECUTABLE_LINKER__{name}"
                    : inputs is [var one] && linked.Contains(one) && command.Contains(" -E touch_nocreate ", StringComparison.Ordinal) ? "CMAKE_SYMLINK_LIBRARY"
                    : OwnSteps.Rule;

                if (CMakeNinjaRule.Links(new(does, [], [], null, null, string.Empty)))
                {
                    _ = linked.Add(output);
                }

                if (seen.Add((output, command)) || does == NinjaManifest.PhonyRule)
                {
                    edges.Add(new(does, [output], inputs, how is { How: not "custom" } ? how.Value.Source : null, how is { How: "custom" } ? "gcc" : null, command));
                }
            }

            // Built where the whole of the target is.
            edges.Add(new(NinjaManifest.PhonyRule, [own + "/all"], [own + "/build"], null, null, string.Empty));

            // What CMake writes beside a target to build it by, whose content the command holds or that says nothing of what is made.
            bool IsKept(string file)
                => PathContainment.Forward(file) is var forward && forward.StartsWith(own + "/", StringComparison.Ordinal) && !forward[(own.Length + 1)..].Contains('/')
                    && Path.GetExtension(forward) is ".make" or ".rsp" or ".ts" or ".txt";

            string CommandOf(Rule rule)
            {
                var command = string.Join(" \n ", rule.Recipe.Where(line => !IsProgress(line)).Select(line => line.TrimStart('\t', ' ', '@')));
                command = Variable.Replace(command, value => variables.GetValueOrDefault(value.Groups["name"].Value, string.Empty)).Replace("$$", "$", StringComparison.Ordinal);
                var words = Worded.Matches(command).Select(file => file.Groups["file"].Value).ToList();

                if (words.Count == 0)
                {
                    return command;
                }

                // Said from where the target's steps run, and each file it is made of as the rule names it: a library is told by them.
                var named = rule.From.Where(file => fromTop(file) is not null).DistinctBy(file => fromTop(file)!, StringComparer.Ordinal).ToDictionary(file => fromTop(file)!, StringComparer.Ordinal);
                var read = new HashSet<string>(StringComparer.Ordinal);
                var left = new Queue<string>(words);

                while (left.TryDequeue(out var file))
                {
                    Work.Step();

                    if ((SpeltPath.Whole(file, ranIn) is { } beside && fileSystem.IsFileOrUnlooked(beside) ? beside : fromTop(file)) is { } at && read.Add(at) && fileSystem.IsFileOrUnlooked(at))
                    {
                        var held = fileSystem.ReadAllText(at);
                        command += "\n" + string.Join(' ', OwnObjects.Replace(held, string.Empty).Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                            .Select(word => SpeltPath.Whole(word.Trim('"'), ranIn) is { } place && named.TryGetValue(place, out var input) ? input : word));

                        foreach (Match more in Worded.Matches(held))
                        {
                            left.Enqueue(more.Groups["file"].Value);
                        }
                    }
                }

                return command;
            }
        }

        var targets = Path.Combine(directory, CMakeBuilds.OwnDirectoryName, "Makefile2");

        // Which targets a build of all comes to: those of each directory, and what each waits on.
        foreach (var rule in fileSystem.IsFileOrUnlooked(targets) ? RulesIn(LineJoins.Replace(fileSystem.ReadAllText(targets), " ")) : [])
        {
            if (rule.Made is [var whole] && (whole == "all" || whole.EndsWith("/all", StringComparison.Ordinal)))
            {
                edges.Add(new(NinjaManifest.PhonyRule, [whole], rule.From, null, null, string.Empty));
            }
        }

        return edges;

        // Of each file made, whole, what it is compiled of and by what kind of compiler, or that a command says what it read.
        Dictionary<string, (string How, string Source)?> Made(string info)
        {
            var made = new Dictionary<string, (string, string)?>(StringComparer.Ordinal);

            foreach (var set in fileSystem.IsFileOrUnlooked(info) ? Sets.Matches(fileSystem.ReadAllText(info)) : Enumerable.Empty<Match>())
            {
                foreach (var row in ValuesIn(set).Chunk(set.Groups["name"].Value == Told ? 4 : 2).Where(row => row.Length > 1))
                {
                    // One of no source is what a link says it read, which no compile makes.
                    if (fromTop(row[1]) is { } whole && (row[0].Length > 0 || row is [_, _, "custom", _]))
                    {
                        _ = made.TryAdd(whole, (row.Length == 4 ? row[2] : string.Empty, row[0]));
                    }
                }
            }

            return made;
        }
    }

    /// <summary>Whether a line of a recipe only says how far the build has come, which another step's coming moves.</summary>
    private static bool IsProgress(string line)
        => line.TrimStart('\t') is var said && (said.StartsWith("@$(CMAKE_COMMAND) -E cmake_echo_color ", StringComparison.Ordinal) || said.StartsWith("@$(CMAKE_COMMAND) -E cmake_progress_", StringComparison.Ordinal) || said.StartsWith("@echo ", StringComparison.Ordinal));

    /// <summary>What a makefile says is made, what of, and the lines that make it.</summary>
    private sealed record Rule(IReadOnlyList<string> Made, IReadOnlyList<string> From, IReadOnlyList<string> Recipe);

    /// <summary>Each rule of <paramref name="text"/>, the lines that say what one thing is made of put together. What names no file there is none of them, as what make itself is told; and so where a variable is set.</summary>
    private static IEnumerable<Rule> RulesIn(string text)
    {
        var rules = new Dictionary<string, (List<string> From, List<string> Recipe)>(StringComparer.Ordinal);
        var order = new List<string>();
        List<string>? recipe = null;
        var isWithin = false;

        foreach (var line in Work.Each(Lines(text)))
        {
            // NMake gives a command words of the makefile's own, from the line after "@<<" to one that begins with "<<": more of the recipe may follow them.
            if (isWithin && line.StartsWith("<<", StringComparison.Ordinal))
            {
                isWithin = false;
            }
            else if (isWithin || line[0] is '\t' or ' ')
            {
                recipe?.Add(line);
                isWithin |= line.EndsWith("<<", StringComparison.Ordinal);
            }
            else if (line[0] != '#' && !line.Contains(" = ", StringComparison.Ordinal))
            {
                var (made, from) = Split(line);

                if (!rules.TryGetValue(made, out var rule))
                {
                    rules[made] = rule = ([], []);
                    order.Add(made);
                }

                rule.From.AddRange(NamesIn(from));
                recipe = rule.Recipe;
            }
        }

        return order.Select(made => new Rule([.. NamesIn(made)], rules[made].From, rules[made].Recipe));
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

    /// <summary>The file CMake names each target's directory in, of the build in <paramref name="directory"/>.</summary>
    internal static string TargetsOf(string directory) => Path.Combine(directory, CMakeBuilds.OwnDirectoryName, CMakeBuilds.TargetsFileName);

    /// <summary>The directory of each target of the build in <paramref name="directory"/>, whole: none, where nothing has been generated yet.</summary>
    internal static IEnumerable<string> TargetsIn(IFileSystem fileSystem, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var targets = TargetsOf(directory);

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
    internal static List<string> Listed(string rules)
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
