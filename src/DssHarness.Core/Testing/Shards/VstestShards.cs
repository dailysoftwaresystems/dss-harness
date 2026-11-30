using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of <c>dotnet test</c> on VSTest in shards, each class a unit: listed by their fully qualified names, given by
/// those names in its filter, and read back from a TRX of each assembly.
/// </summary>
/// <remarks>
/// <para>
/// Measured with the .NET SDKs 10.0.115 and 11.0.100. <c>dotnet test --list-tests</c> shows a test by the name it is shown
/// by, which may say neither its class nor its method, but says which assemblies it would run; asked of those,
/// <c>dotnet vstest</c> writes their fully qualified names, a theory's once, and runs none. A directory nothing was built
/// in makes <c>dotnet test</c> list nothing and exit 0, so a listing that names no assembly is never one of no tests. What
/// a project sets of its own - a <c>RunSettingsFilePath</c> - reaches the first and not the second, so a second that names
/// more tests than the first shows is refused.
/// </para>
/// <para>
/// <c>FullyQualifiedName=</c> matches a whole name, its nesting, its arguments and letters of any script among it, and
/// reads no difference of case, so classes that differ by case alone are dealt as one. What VSTest reads specially stands
/// after a <c>\</c>; MSBuild, which carries the filter there, reads <c>%XX</c>, and one character it reads specially - a
/// quotation mark - otherwise ends the whole command. A filter that matches nothing in one assembly, or in any, passes. Two
/// TRX loggers write as the last alone says.
/// </para>
/// </remarks>
public sealed class VstestShards : ITestShardStrategy
{
    private const string List = "--list-tests";
    private const string Filter = "--filter";
    private const string Trx = "trx";
    private const string Named = "FullyQualifiedName=";

    private static readonly string[] Loggers = ["--logger", "-l"];
    private static readonly string[] Settings = ["--settings", "-s"];

    /// <summary>The line VSTest says an assembly on, in English as the listing asks for it.</summary>
    private static readonly Regex AssemblyLine = LinearRegex.Compile(@"^Test run for (?<assembly>.+) \((?<framework>[^()]*)\)$");

    /// <summary>A character written as MSBuild carries any: a percent sign and its two hexadecimal digits.</summary>
    private static readonly Regex Written = LinearRegex.Compile("%[0-9A-Fa-f]{2}");

    /// <inheritdoc/>
    public string Runner => "dotnet test on VSTest";

    /// <inheritdoc/>
    public string Reports => "*.trx";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Invocation.RunsTestsOf(DotnetAdapter.ProgramName) && !DotnetTestPlatform.IsTestingPlatformFrom(tests.Files, tests.Start);
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (own, _) = DotnetOptions.Parts(tests.Command.Arguments);

        if (own.FirstOrDefault(argument => !argument.StartsWith('-') && argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) is { } assembly)
        {
            return $"its dotnet test is given the assembly '{assembly}', whose tests the harness knows no way to split: give it the "
                + "project the leg builds";
        }

        return !own.Contains(DotnetTest.NoBuild, StringComparer.Ordinal)
            ? DotnetOptions.Builds
            : DotnetOptions.Values(own, DotnetOptions.ResultsDirectory).Select(results => ShardReports.Apart(tests, results)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing?> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (own, after) = DotnetOptions.Parts(tests.Command.Arguments);

        var answer = await tests
            .Ask(DotnetOptions.InEnglish(tests.Command with { Arguments = DotnetOptions.Added(tests.Command.Arguments, List) }), cancellationToken)
            .ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted($"dotnet test {List} failed: {answer.Said}");
        }

        var lines = LineEnds.Lines(answer.Output);
        var assemblies = lines
            .Select(line => AssemblyLine.Match(line))
            .Where(line => line.Success)
            .Select(line => (Path: line.Groups["assembly"].Value, Framework: line.Groups["framework"].Value))
            .Distinct()
            .ToList();
        var shown = lines.Count(line => line.StartsWith("    ", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(line));

        if (assemblies.Count == 0)
        {
            throw Unlisted($"dotnet test {List} named no test assembly, so nothing says the leg's build is there");
        }

        DotnetOptions.RefuseOneReportOf(
            DotnetOptions.Values(own, Loggers).LastOrDefault(IsTrx)?.Split(';')
                .Select(part => part.Split('=', 2))
                .FirstOrDefault(part => part is [var key, _] && string.Equals(key.Trim(), "LogFileName", StringComparison.OrdinalIgnoreCase))?[1],
            assemblies.Count);

        var names = new List<string>();
        var asked = 0;

        // Each framework's apart: VSTest runs one at a time, and passes over an assembly of another. As many of its
        // assemblies at once as one command line holds.
        foreach (var framework in assemblies.GroupBy(assembly => assembly.Framework, assembly => assembly.Path))
        {
            var divided = GivenText.Divide(framework, path => path.Length + 3, 0, out var tooLong)
                ?? throw Unlisted($"the path of '{tooLong}' is longer than a command line holds");

            foreach (var run in divided)
            {
                names.AddRange(await NamesAsync(tests, run, own, after, $"names-{++asked}.txt", cancellationToken).ConfigureAwait(false));
            }
        }

        if (names.Count == 0 && shown > 0)
        {
            throw Unlisted($"dotnet vstest named none of the {ReportText.Counted(shown, "test")} dotnet test lists");
        }

        if (names.Count > shown)
        {
            throw Unlisted(
                $"dotnet test would run {ReportText.Counted(shown, "test")}, and dotnet vstest named {names.Count.ToString(CultureInfo.InvariantCulture)}: "
                + "a project sets what chooses its tests - a RunSettingsFilePath, say - where the listing does not read it. Give it in the "
                + "invocation, as a filter or with --settings");
        }

        return new TestListing(UnitsOf(names));
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        // Each name once, whatever its case: VSTest reads no difference, and given both would run each test of either.
        var names = units
            .SelectMany(unit => unit.Tests)
            .Select(test => test.Given)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => Named + Escaped(name));
        var chosen = DotnetOptions.Values(DotnetOptions.Parts(tests.Command.Arguments).Own, Filter) is [.., var filter] ? filter : null;
        var (begins, ends) = chosen is null ? (string.Empty, string.Empty) : ($"({chosen})&(", ")");

        var runs = GivenText.Divide(names, name => name.Length + 1, begins.Length + ends.Length, out var tooLong)
            ?? throw new HarnessException(
                HarnessExit.Refused,
                $"A command line does not hold '{tooLong}' beside the filter the leg's tests are chosen by, so dotnet test cannot be given "
                + "it. Nothing of its tests was run. Choose them by a shorter filter.");

        return [.. runs.Select(run => Reported(next(), begins + string.Join('|', run) + ends))];
    }

    /// <inheritdoc/>
    public ShardRun Split(SplitTests tests, int shard, int shards, ShardRun run)
        => throw new NotSupportedException("VSTest lists its tests, and is given the ones each shard was dealt.");

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>
    /// The class a fully qualified name is of: what stands before its last dot outside brackets and quotation marks, since
    /// a name may hold a test's arguments and they may hold dots; the whole name where it holds none.
    /// </summary>
    /// <param name="name">A test's fully qualified name.</param>
    internal static string ClassOf(string name)
    {
        var (last, depth, quoted) = (-1, 0, false);

        for (var at = 0; at < name.Length; at++)
        {
            switch (name[at])
            {
                case '\\' when quoted:
                    at++;
                    break;

                case '"':
                    quoted = !quoted;
                    break;

                case '(' or '<' or '[' when !quoted:
                    depth++;
                    break;

                case ')' or '>' or ']' when !quoted:
                    depth = Math.Max(0, depth - 1);
                    break;

                case '.' when !quoted && depth == 0:
                    last = at;
                    break;
            }
        }

        return last > 0 ? name[..last] : name;
    }

    /// <summary>The fully qualified names of what the command chooses of <paramref name="assemblies"/>.</summary>
    private static async Task<IReadOnlyList<string>> NamesAsync(
        SplitTests tests,
        IReadOnlyList<string> assemblies,
        IReadOnlyList<string> own,
        IReadOnlyList<string> after,
        string file,
        CancellationToken cancellationToken)
    {
        var written = Path.Combine(tests.Results, file);

        // What chooses them, as this asks for it: the filter as MSBuild would have handed it on.
        IReadOnlyList<string> arguments =
        [
            "vstest",
            .. assemblies,
            "--ListFullyQualifiedTests",
            $"--ListTestsTargetPath:{written}",
            .. DotnetOptions.Values(own, Filter).TakeLast(1).Select(filter => $"--TestCaseFilter:{Read(filter)}"),
            .. DotnetOptions.Values(own, Settings).TakeLast(1).Select(settings => $"--Settings:{settings}"),
            .. DotnetOptions.Values(own, "--test-adapter-path").Select(adapters => $"--TestAdapterPath:{adapters}"),
            .. after.Count > 0 ? [DotnetOptions.Ends, .. after] : Array.Empty<string>(),
        ];
        var answer = await tests.Ask(tests.Command with { Arguments = arguments }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Files.FileExists(written))
        {
            throw Unlisted($"dotnet vstest could not name the tests of {string.Join(", ", assemblies)}: {answer.Said}");
        }

        return [.. LineEnds.Lines(tests.Files.ReadAllText(written)).Where(line => line.Length > 0)];
    }

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");

    /// <summary>A unit for each class, over every assembly it is in; those that differ by case alone are dealt as one.</summary>
    private static IReadOnlyList<TestUnit> UnitsOf(IReadOnlyList<string> names)
    {
        var classes = names.GroupBy(ClassOf, StringComparer.Ordinal).ToList();
        var alike = classes
            .GroupBy(named => named.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Skip(1).Any())
            .ToDictionary(group => group.Key, group => group.First().Key, StringComparer.OrdinalIgnoreCase);

        return
        [
            .. classes.Select(named => new TestUnit(named.Key, [.. named.Select(name => new ListedTest(name, name))])
            {
                Together = alike.GetValueOrDefault(named.Key),
            }),
        ];
    }

    /// <summary><paramref name="run"/> with its filter, reporting each test into its own results directory.</summary>
    private static ShardRun Reported(ShardRun run, string filter)
    {
        var (own, _) = DotnetOptions.Parts(run.Command.Arguments);
        List<string> added = [Filter, filter];

        if (!DotnetOptions.Values(own, Loggers).Any(IsTrx))
        {
            added.AddRange([Loggers[0], Trx]);
        }

        if (DotnetOptions.Values(own, DotnetOptions.ResultsDirectory).Count == 0)
        {
            added.AddRange([DotnetOptions.ResultsDirectory, run.Results]);
        }

        IReadOnlyList<string> kept = [.. DotnetOptions.Without(own, Filter), .. run.Command.Arguments.Skip(own.Count)];

        return run with { Command = run.Command with { Arguments = DotnetOptions.Added(kept, added) } };
    }

    /// <summary>Whether a logger is the one that writes a TRX.</summary>
    private static bool IsTrx(string logger) => string.Equals(logger.Split(';')[0].Trim(), Trx, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="name"/> as a filter's value that is read as itself: what VSTest reads specially after a <c>\</c>, and
    /// then what MSBuild does as its <c>%XX</c>.
    /// </summary>
    private static string Escaped(string name)
    {
        var escaped = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            if (character is '\\' or '(' or ')' or '&' or '|' or '=' or '!' or '~')
            {
                escaped.Append('\\').Append(character);
            }
            else if (character is '%' or ';' or '"' or '$' or '@' or ',' or '\'')
            {
                escaped.Append(CultureInfo.InvariantCulture, $"%{(int)character:X2}");
            }
            else
            {
                escaped.Append(character);
            }
        }

        return escaped.ToString();
    }

    /// <summary><paramref name="filter"/> as MSBuild reads it.</summary>
    private static string Read(string filter)
        => Written.Replace(filter, written => ((char)int.Parse(written.ValueSpan[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
}
