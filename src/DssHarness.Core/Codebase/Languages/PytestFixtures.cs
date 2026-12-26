using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>Where pytest says a function is: its file, from the folder it ran in or whole, and the line its code begins on - its first decorator's, where it has one.</summary>
/// <param name="Path">The file, with forward separators.</param>
/// <param name="Line">The line, from 1.</param>
internal readonly record struct PytestPlace(string Path, int Line);

/// <summary>The fixtures one test runs with, as pytest bound them: each with the name a test asks for it by and where the function that makes it is.</summary>
/// <param name="Test">Where the test's function is.</param>
/// <param name="Fixtures">Its fixtures, those its fixtures ask for and those used for every test among them.</param>
internal sealed record PytestUse(PytestPlace Test, IReadOnlyList<(string Name, PytestPlace At)> Fixtures);

/// <summary>What pytest answered of the files it was given.</summary>
/// <param name="Uses">What each test it collected runs with, in its order.</param>
/// <param name="Uncollected">Each file, or folder, it could not collect, by its path from <paramref name="Root"/> with forward separators, with what it says of it.</param>
/// <param name="Root">The folder it names those from; null where it says none.</param>
/// <param name="LeftOut">How many tests it collected and left out, as an option or code of the project has it: which, it says not.</param>
internal sealed record PytestAnswer(IReadOnlyList<PytestUse> Uses, IReadOnlyDictionary<string, PytestError> Uncollected, string? Root, int LeftOut);

/// <summary>What pytest says of a file it could not collect.</summary>
/// <param name="Why">What is wrong, the last line of its error.</param>
/// <param name="Through">Each file its words say the error came through, as they name it: from the folder it ran in, or whole.</param>
internal sealed record PytestError(string Why, IReadOnlyList<string> Through)
{
    /// <summary>
    /// Whether <paramref name="why"/> says a module is nowhere, as one of a package not installed is: what the files the error came through import, and whether that is there, mends it, and
    /// not what another file they import holds.
    /// </summary>
    /// <param name="why">What pytest says is wrong (<see cref="Why"/>).</param>
    public static bool IsOfNoModule(string why) => why.StartsWith("ModuleNotFoundError: ", StringComparison.Ordinal);

    /// <summary>
    /// Whether it says the file was not looked at for another collected before it that has its module's name, as two of one name in folders that are no packages have: a run of its own collects it.
    /// </summary>
    public bool IsOfOneName => Why.StartsWith("import file mismatch", StringComparison.Ordinal);
}

/// <summary>
/// What binds a fixture to the test that names it: pytest itself, asked for each test's fixtures (<c>--fixtures-per-test</c>),
/// which collects the tests - and so loads the project's <c>conftest.py</c> and test files - and runs none. No type checker binds
/// one, and no copy of pytest's rule is asked. It names of each name the one fixture the test is given: one that a fixture of the
/// same name stands before, and asks for in turn, it does not name, nor one a test asks for as it runs
/// (<c>request.getfixturevalue</c>): neither is bound.
/// </summary>
internal static class PytestFixtures
{
    private const string Used = "fixtures used by ";

    /// <summary>What it writes before a fixture of its own.</summary>
    private const string Its = ".../";

    /// <summary>
    /// The folder a run over the file <paramref name="path"/> is started in: <paramref name="home"/>, its configuration's; but where a folder between has a bracket in its name, the last that has, for pytest takes the bracket of a path
    /// it is given for the values of a test's parameters, and finds its configuration from there all the same. Null where the file's own name has one, which no folder leaves out.
    /// </summary>
    /// <param name="home">The folder, from the root; empty for the root.</param>
    /// <param name="path">The file, from the root, in it.</param>
    public static string? StartsIn(string home, string path)
    {
        ArgumentNullException.ThrowIfNull(home);
        ArgumentNullException.ThrowIfNull(path);

        return path.LastIndexOf('[') is var bracket && bracket < home.Length ? home
            : path.IndexOf('/', bracket) is var end and >= 0 ? path[..end] : null;
    }

    /// <summary>Why a file whose own name holds a bracket is not asked of (<see cref="StartsIn"/>).</summary>
    public const string Unasked = "pytest takes the bracket in the file's name for the values of a test's parameters, so it can be asked of none";

    /// <summary>
    /// Its arguments, each over what the project's options say of the same: its verbosity whole, so a fixture whose name begins with an
    /// underscore is named too, every error it collects by, each told, and no test left out by a mark or a name. What it keeps of a run goes in
    /// a folder of the graph's, never the project's, that is empty as each run starts: an option that goes by the tests that last failed finds none there, and leaves none out.
    /// </summary>
    /// <param name="cache">That folder, full, of the one run alone.</param>
    /// <param name="options">The options the project's configuration has every run take, its <c>addopts</c>; null where it sets none, or none that can be read.</param>
    public static IReadOnlyList<string> Arguments(string cache, IReadOnlyList<string>? options = null)
        => ["--fixtures-per-test", "--verbosity=1", "--color=no", "--maxfail=0", "--tb=short", "-m", "", "-k", "", "-o", $"cache_dir={cache}", "-o", "log_file=", .. options is not null && Without(options) is { } others ? (string[])["-o", $"addopts={string.Join(' ', others.Select(Quoted))}"] : []];

    /// <summary>
    /// The options by which a run writes beside the code, or sends what it printed to a site: pytest's own, and those of the plugins its documentation names for reports and for coverage, which takes out what an earlier run of the project's left as it starts.
    /// </summary>
    private static readonly string[] Writing = ["--junitxml", "--junit-xml", "--log-file", "--pastebin", "--debug", "--html", "--report-log", "--json-report", "--json-report-file", "--alluredir"];

    /// <summary>
    /// The options that have pytest collect the examples a documentation holds, which no node of the graph is: asked for the fixtures of one that an <c>autouse</c> fixture is used for, pytest breaks off, and answers of no
    /// test after it.
    /// </summary>
    private static readonly string[] Documentation = ["--doctest-modules", "--doctest-glob"];

    /// <summary><paramref name="options"/> without those that write or send (<see cref="Writing"/>), those that collect no test of the code's (<see cref="Documentation"/>), and without coverage's, whose names all begin alike; null where none is among them.</summary>
    private static List<string>? Without(IReadOnlyList<string> options)
    {
        var others = new List<string>();

        for (var at = 0; at < options.Count; at++)
        {
            Work.Step();
            var name = options[at].Split('=')[0];

            if (name != "--cov" && !name.StartsWith("--cov-", StringComparison.Ordinal) && !Writing.Contains(name, StringComparer.Ordinal) && !Documentation.Contains(name, StringComparer.Ordinal))
            {
                others.Add(options[at]);
            }
            else if (name == options[at] && name is not ("--doctest-modules" or "--json-report" or "--cov-append" or "--cov-branch" or "--cov-reset") && at + 1 < options.Count && options[at + 1] is not ['-', ..])
            {
                // Its value, written apart.
                at++;
            }
        }

        return others.Count == options.Count ? null : others;
    }

    /// <summary>A word as pytest reads it back out of its options (<see cref="Pytest.PytestConfiguration.ShellWords"/>).</summary>
    private static string Quoted(string word) => $"'{word.Replace("'", "'\"'\"'", StringComparison.Ordinal)}'";

    /// <summary>Whether a run that ended so is one of a pytest that reads no file of arguments, which takes <paramref name="given"/> for a file of tests: it is asked of the whole folder it runs in.</summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    /// <param name="given">The argument that names the file of arguments.</param>
    public static bool ReadsNoArguments(int exit, string error, string given)
    {
        ArgumentNullException.ThrowIfNull(error);
        return exit == Usage && error.Contains($"file or directory not found: {given}", StringComparison.Ordinal);
    }

    /// <summary>Why a run that ended with <paramref name="exit"/> is no answer; null where it is one: pytest ends 0 where it collected, whatever it could not, and 5 where it found no test.</summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="output">What it wrote to its output.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    public static string? Failure(int exit, string output, string error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (exit is 0 or 5)
        {
            return null;
        }

        var said = Lines(error) is { Count: > 0 } errors ? errors : Lines(output);
        return $"pytest ended with {exit.ToString(CultureInfo.InvariantCulture)}" + (said switch
        {
            [] => " and said nothing",
            [var only] => $": {only}",
            _ => $": {said[0]} {Error(said[^1])}",
        });

        static List<string> Lines(string text) => [.. Work.Each(text.ReplaceLineEndings("\n").Split('\n')).Select(line => line.Trim()).Where(line => line.Length > 0)];
    }

    /// <summary>What pytest says before the <c>conftest.py</c> it could not load, at which it ends, whichever files it was asked of.</summary>
    private const string Loading = "while loading conftest '";

    /// <summary>The <c>conftest.py</c> a run of pytest ended at, as pytest names it: no run over a file at or below its folder answers; null where it ended at none.</summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    public static string? EndedAt(int exit, string error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return exit == Usage && error.IndexOf(Loading, StringComparison.Ordinal) is var at and >= 0 && error.IndexOf("'.", at + Loading.Length, StringComparison.Ordinal) is var end and >= 0 ? error[(at + Loading.Length)..end] : null;
    }

    /// <summary>Whether a run ended at an option pytest does not know, which its configuration gives every run.</summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    public static bool EndedAtAnOption(int exit, string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return exit == Usage && error.Contains(": error: unrecognized arguments: ", StringComparison.Ordinal);
    }

    /// <summary>What pytest ends with where it takes not what it was given: its options, its configuration, a file it was asked of or a <c>conftest.py</c> (<see cref="EndedAt"/>).</summary>
    internal const int Usage = 4;

    /// <summary>A line of an error without the letter pytest begins it with.</summary>
    private static string Error(string line) => line.StartsWith("E  ", StringComparison.Ordinal) ? line[1..].Trim() : line;

    /// <summary>How many files it could not collect, and how many tests it left out, on the line that counts what it did.</summary>
    private static readonly Lazy<Regex> Collected = new(() => LinearRegex.Compile(@"^(?:collecting .*)?collected \d+ items?(?: / (?<errors>\d+) errors?)?(?: / (?<out>\d+) deselected)?"));

    /// <summary>A line of an error that names a file it came through: a call's, or that of text Python cannot parse.</summary>
    private static readonly Lazy<Regex> Came = new(() => LinearRegex.Compile(@"^(?:(?<path>[^\s'""].*?):\d+: |E +File ""(?<path>[^""]+)"", line \d+)"));

    private const string NotCollected = "ERROR collecting ";

    private const string Unsaid = "it says not why";

    /// <summary>
    /// The fixtures of each test <paramref name="output"/> says, in its order, a test with several cases once for each; pytest's own
    /// left out, which no file of the project declares; and each file it could not collect, of whose tests it says nothing. Read
    /// strictly: a test whose place, or a fixture whose place, is written in no way this reader knows, an output that does not say how
    /// much was collected, or one that counts more files not collected than it names, makes the whole answer none, with why.
    /// </summary>
    /// <param name="output">What pytest wrote to its output.</param>
    /// <param name="unread">What is not written as it is known; null where all is.</param>
    public static PytestAnswer? Read(string output, out string? unread)
    {
        ArgumentNullException.ThrowIfNull(output);

        unread = null;
        var uses = new List<PytestUse>();
        List<(string, PytestPlace)>? fixtures = null;
        var uncollected = new Dictionary<string, (string Why, SortedSet<string> Through)>(StringComparer.Ordinal);
        string? failing = null;
        string? root = null;
        int? errors = null;
        var leftOut = 0;
        var lines = output.ReplaceLineEndings("\n").Split('\n');

        for (var at = 0; at < lines.Length; at++)
        {
            Work.Step();
            var line = lines[at];

            if (line is ['_', ..] && line.Trim('_', ' ') is var headed && headed.StartsWith(NotCollected, StringComparison.Ordinal))
            {
                failing = PathContainment.Forward(headed[NotCollected.Length..]);
                uncollected[failing] = (Unsaid, new(StringComparer.Ordinal));
                fixtures = null;
            }
            else if (failing is not null)
            {
                if (Came.Value.Match(line) is { Success: true } came)
                {
                    uncollected[failing].Through.Add(PathContainment.Forward(came.Groups["path"].Value));
                }

                if (line.StartsWith("E  ", StringComparison.Ordinal))
                {
                    uncollected[failing] = uncollected[failing] with { Why = Error(line) };
                }
                else if (uncollected[failing].Why == Unsaid && line is not ['=', ..] && line.Trim() is { Length: > 0 } first)
                {
                    uncollected[failing] = uncollected[failing] with { Why = first.TrimEnd(':') };
                }
                else if (line is ['=', ..])
                {
                    failing = null;
                }
            }
            else if (root is null && line.StartsWith("rootdir: ", StringComparison.Ordinal))
            {
                root = line["rootdir: ".Length..].Split(", configfile: ")[0].Split(", inifile: ")[0];
            }
            else if (errors is null && Collected.Value.Match(line) is { Success: true } counted)
            {
                errors = counted.Groups["errors"] is { Success: true, Value: var many } ? int.Parse(many, CultureInfo.InvariantCulture) : 0;
                leftOut = counted.Groups["out"] is { Success: true, Value: var some } ? int.Parse(some, CultureInfo.InvariantCulture) : 0;
            }
            else if (line is ['-', ..] && line.Trim('-', ' ').StartsWith(Used, StringComparison.Ordinal))
            {
                var place = at + 1 < lines.Length ? lines[++at].Trim('-', ' ') : string.Empty;

                if (place is not ['(', .., ')'] || PlaceOf(place[1..^1]) is not { } test)
                {
                    unread = $"where a test is, after '{line.Trim('-', ' ')}'";
                    return null;
                }

                fixtures = [];
                uses.Add(new(test, fixtures));
            }
            else if (line.Length == 0 || line[0] == '=')
            {
                // A test's fixtures end at a blank line, as what its documentation holds is indented.
                fixtures = null;
            }
            else if (fixtures is not null && line[0] != ' ')
            {
                if (line.IndexOf(" -- ", StringComparison.Ordinal) is not (> 0 and var parts) || PlaceOf(line[(parts + 4)..]) is not { } made)
                {
                    unread = $"where a fixture is, in '{line}'";
                    return null;
                }

                if (!made.Path.StartsWith(Its, StringComparison.Ordinal))
                {
                    fixtures.Add((line[..parts], made));
                }
            }
        }

        unread = errors is not { } not ? "how many tests it collected"
            : not > uncollected.Count ? "which files it could not collect"
            : null;

        return unread is null ? new(uses, uncollected.ToDictionary(file => file.Key, file => new PytestError(file.Value.Why, [.. file.Value.Through]), StringComparer.Ordinal), root, leftOut) : null;
    }

    /// <summary>The place <paramref name="written"/> says: a path, a colon and the line after the one the code begins on, as pytest counts it.</summary>
    private static PytestPlace? PlaceOf(string written)
        => written.LastIndexOf(':') is > 0 and var colon && int.TryParse(written[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 1
            ? new(PathContainment.Forward(written[..colon]), line - 1)
            : null;
}
