using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Projects;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of <c>dotnet test</c> on VSTest in shards, each class a unit: listed by their fully qualified names, given by
/// those names in its filter, and read back from a TRX of each assembly.
/// </summary>
/// <remarks>
/// <para>
/// Measured with the .NET SDKs 10.0.115 and 11.0.100. <c>dotnet test --list-tests</c> shows a test by the name it is shown
/// by, which may say neither its class nor its method, but says which assemblies it would run; asked of one,
/// <c>dotnet vstest</c> writes its tests' fully qualified names and runs none. A directory nothing was built in makes
/// <c>dotnet test</c> list nothing and exit 0, so a listing that names no assembly is never one of no tests. Each assembly
/// is asked by itself, so one of whose tests none is named is known, and with what its own project gives VSTest
/// (<see cref="VstestAssembly"/>): the filter of a project's settings file and that of the command choose together, in a
/// listing and in a run.
/// </para>
/// <para>
/// A theory's name is written once for all its rows only where VSTest finds them together: it looks for a name it wrote
/// already among those of one batch, which ends by how many tests it found and by how long that took. So what it writes of
/// an assembly is read as a set of names, never counted. Two assemblies that hold a test of one name each run it.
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
    private const string ByName = "FullyQualifiedName=";

    private static readonly string[] Loggers = [.. DotnetTest.Loggers];

    /// <summary>What a TRX logger is given that says where its report goes: under the results directory, unless it says otherwise.</summary>
    private static readonly string[] ReportNames = ["LogFileName", "LogFilePrefix"];

    /// <summary>The line VSTest says an assembly on, in English as the listing asks for it.</summary>
    private static readonly Regex AssemblyLine = LinearRegex.Compile(@"^Test run for (?<assembly>.+) \((?<framework>[^()]*)\)$");

    /// <inheritdoc/>
    public string Runner => "dotnet test on VSTest";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <inheritdoc/>
    public string? NameIn(TestUnit unit, AffectedTest test) => DotnetClasses.NameIn(unit, test);

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => DotnetClasses.Frameworks;

    /// <inheritdoc/>
    /// <remarks>The class that runs it, by the name its listing gives a class (<see cref="DotnetClasses.Holding"/>).</remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => DotnetClasses.Holding(listing, test);

    /// <inheritdoc/>
    public IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack) => DotnetClasses.OfProjects(listing, lack);

    /// <inheritdoc/>
    /// <remarks>A class listed by a name its source gives it (<see cref="DotnetClasses.MayHold"/>).</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => DotnetClasses.MayHold(listing, ask);

    /// <summary>What dotnet test on VSTest ends with wherever its run failed.</summary>
    private const int Failed = 1;

    /// <inheritdoc/>
    /// <remarks>
    /// It ends 1 for whatever failed its run. VSTest fails one by a red test, by an error a part of it tells and by its end before
    /// its time, and each TRX holds all three (<see cref="TrxRunSummary"/>); what else MSBuild runs beside the tests fails it by an
    /// error MSBuild prints - a coverage bound of <c>coverlet.msbuild</c> in a project whose tests pass, where one whose tests
    /// fail is stopped there and asked for none.
    /// </remarks>
    public string? Tells
        => $"its exit code {Failed}, where its reports hold an outcome of each test it was dealt, one of them of each test project it started, each of those that say their run failed holds a red test and names no "
            + "error but the line its adapter tells of one, and MSBuild printed no error, and nothing it is given has it print none";

    /// <inheritdoc/>
    public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken) => Task.FromResult(Beyond(ended));

    /// <summary>Why a run that failed, as <paramref name="ended"/> says, may have failed beyond its red tests; <see langword="null"/> where it did not (<see cref="Tells"/>).</summary>
    private static string? Beyond(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.ExitCode != Failed)
        {
            return $"dotnet test on VSTest ended {ended.Code}, and it ends {Failed} where a test failed";
        }

        var why = new List<string>();

        if (ended.Unreported is { } unreported)
        {
            why.Add(unreported);
        }

        var reports = ended.Reports();

        if (ended.Started is not { Count: > 0 } started)
        {
            why.Add("MSBuild said nothing of the test projects it was about to start, so whether each wrote a report is not read");
        }
        else if (started.Count != reports.Count)
        {
            why.Add($"it started {ReportText.Counted(started.Count, "test project")} and wrote {ReportText.Counted(reports.Count, "report")}");
        }

        foreach (var report in reports)
        {
            TrxRunSummary? said = null;
            var name = PathContainment.Forward(Path.GetFileName(report));

            if (ShardReports.SaysOfItsRun(ended.Tests.Files, ended.Tests.Root, report, stream => said = TrxRunSummary.Read(stream)) is { } unread)
            {
                why.Add(unread);
            }
            else if (said!.Failed is null)
            {
                why.Add($"its report '{name}' does not say how its run came out");
            }
            else if (said.Errors is [var first, ..])
            {
                why.Add($"its report '{name}' names {ReportText.Counted(said.Errors.Count, "error")} beside its tests, the first '{ReportText.Printable(LineEnds.Lines(first)[0])}'");
            }
            else if (said is { Failed: true, Red: 0 })
            {
                why.Add($"its report '{name}' says its run failed, and holds no red test");
            }
        }

        try
        {
            if (ended.Output.Lines().FirstOrDefault(line => MSBuildEnd.SaysError(line)) is { } error)
            {
                why.Add($"MSBuild printed an error: '{ReportText.Printable(error.Trim())}'");
            }
        }
        catch (Execution.PhaseOutputUnreadException)
        {
            why.Add("what it printed could not be read, so whether MSBuild printed an error is not known");
        }

        if (Quiets(ended) is { } quiets)
        {
            why.Add($"it is given '{quiets}', by which MSBuild may print no error, or not as it is read");
        }

        return why.Count == 0 ? null : $"dotnet test on VSTest ends {Failed} wherever its run failed, and {ReportText.Apart(why)}";
    }

    /// <summary>
    /// A switch of MSBuild's that says what it prints on its console, that it prints nothing there, or that its terminal logger prints it, which writes an error, a red test's among them, in a form of its own; where
    /// that is off, or its own choice, which a console that is no terminal is not, it is not among them.
    /// </summary>
    private static readonly Regex Quieting = LinearRegex.Compile(
        "^(?:--?|/)(?:(?:noconsolelogger|noconlog|consoleloggerparameters|clp)(?:[:=].*)?|(?:terminallogger|tl|livelogger|ll)(?:[:=](?<how>.*))?)$",
        RegexOptions.IgnoreCase);

    /// <summary>The first such switch the command gives MSBuild, or a response file MSBuild reads does; <see langword="null"/> where there is none.</summary>
    private static string? Quiets(RedRunEnded ended)
    {
        var tests = ended.Tests;
        var (own, _) = DotnetOptions.Parts(ended.Command.Arguments);
        var built = own.FirstOrDefault(word => !word.StartsWith('-') && Built.IsMatch(word)) ?? ".";
        var files = MSBuildResponseFiles.Files(tests.Files, Path.GetFullPath(built, tests.Start), tests.Start, own, tests.Variable);

        return own.Concat(files.SelectMany(file => file.Arguments).Select(argument => MSBuildResponseFiles.Unquoted(argument.Written, out _))).FirstOrDefault(Quiets)
            ?? (Variable(DotnetAdapter.TerminalLogger) is { } how && !IsOff(how) ? $"{DotnetAdapter.TerminalLogger}={how}" : null);

        static bool Quiets(string word) => Quieting.Match(word) is { Success: true } said && !(said.Groups["how"] is { Success: true } logger && IsOff(logger.Value));

        static bool IsOff(string how) => how.Trim() is var said && (said.Length == 0 || said.Equals("off", StringComparison.OrdinalIgnoreCase) || said.Equals("false", StringComparison.OrdinalIgnoreCase) || said.Equals("auto", StringComparison.OrdinalIgnoreCase));

        string? Variable(string name) => ended.Variables.FirstOrDefault(variable => variable.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } given ? given.Value : tests.Variable(name);
    }

    /// <summary>A project or a solution, as a command names one.</summary>
    private static readonly Regex Built = LinearRegex.Compile(@"\.(?:\w*proj|slnx?|slnf)$", RegexOptions.IgnoreCase);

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

        var directories = DotnetOptions.Values(own, DotnetOptions.ResultsDirectory);

        return !own.Contains(DotnetTest.NoBuild, StringComparer.Ordinal)
            ? DotnetOptions.Builds
            : directories.Select(directory => ShardReports.Apart(tests, directory))
                .Concat(ReportNames
                    .Select(name => ReportNamed(own, name))
                    .OfType<string>()
                    .Select(name => ShardReports.Apart(tests, name, directories.LastOrDefault() ?? tests.Results)))
                .FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var (own, after) = DotnetOptions.Parts(tests.Command.Arguments);
        var (assemblies, shown) = await AssembliesAsync(tests, cancellationToken).ConfigureAwait(false);

        // Wherever its name is asked: by the arguments, or a response file they name, as dotnet reads one.
        IReadOnlyList<string> asked = [.. DotnetTest.Given(own, tests.Files, tests.Start, applicationsStart: null).Select(word => word.Text)];

        DotnetOptions.RefuseOneReportOf(
            ReportNamed(asked, ReportNames[0]) is { } named ? (named, $"the {DotnetTest.LoggerFileName} of '{Loggers[0]}'") : null,
            assemblies.Count);

        if (DotnetOptions.Values(own, Filter).Count == 0 && assemblies.FirstOrDefault(assembly => assembly.Filter is not null) is { } filtered)
        {
            throw Unlisted(
                $"the project of '{filtered.File}' chooses its tests by a VSTestTestCaseFilter of its own, '{filtered.Filter}', whose place "
                + "the filter each shard is given takes. Give it in the invocation instead, as a filter");
        }

        var listed = new List<(string Class, ListedTest Test)>();
        var marks = new List<(DotnetMarks Marks, IEnumerable<string> Classes)>();
        string? unmarked = null;

        foreach (var (at, assembly) in assemblies.Index())
        {
            var names = await NamesAsync(tests, assembly, after, Path.Combine(VstestAssembly.DirectoryOf(tests), $"names-{at + 1}.txt"), cancellationToken).ConfigureAwait(false);

            // VSTest reads no difference of case, so of two names that differ in that alone neither can be given without the other.
            var alike = names.GroupBy(name => name, StringComparer.OrdinalIgnoreCase).Where(same => same.Distinct(StringComparer.Ordinal).Skip(1).Any()).Select(same => same.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

            listed.AddRange(names.Select(name => (ClassOf(name), new ListedTest(name, name) { Alone = alike.Contains(name) ? null : name })));

            // Which never run beside each other no listing says: read of the assembly.
            var (said, unread) = DotnetMarks.Read(tests, assembly.File, tests.Start);

            unmarked ??= unread;

            if (said is not null)
            {
                marks.Add((said, names.Select(ClassOf)));
            }
        }

        // Each name it wrote is a row or more of what dotnet test shows.
        return listed.Count <= shown
            ? new TestListing(DotnetClasses.Of(listed, marks)) 
            {
                OneAtATime = unmarked ?? OneWorker.Setting(after) ?? assemblies.Select(assembly => assembly.Settings).OfType<string>().Distinct(StringComparer.Ordinal)
                    .Select(settings => OneWorker.SettingsFile(tests, settings)).FirstOrDefault(said => said is not null),
            }
            : throw Unlisted(
                $"dotnet test would run {ReportText.Counted(shown, "test")}, and dotnet vstest named {listed.Count.ToString(CultureInfo.InvariantCulture)}: "
                + "what chooses a project's tests reaches one of them alone. Give it in the invocation, as a filter or with --settings");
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
            .Select(name => ByName + Escaped(name));
        var chosen = DotnetOptions.Values(DotnetOptions.Parts(tests.Command.Arguments).Own, Filter) is [.., var filter] ? filter : null;
        var (begins, ends) = chosen is null ? (string.Empty, string.Empty) : ($"({chosen})&(", ")");

        var runs = GivenText.Divide(names, name => name.Length + 1, begins.Length + ends.Length + 2, out var tooLong)
            ?? throw new HarnessException(
                HarnessExit.CommandFailed,
                $"A command line does not hold '{tooLong}' beside the filter the leg's tests are chosen by, so dotnet test cannot be given "
                + "it. No test was run. Choose them by a shorter filter.");

        return [.. runs.Select(run => Reported(tests, next(), begins + Whole(string.Join('|', run)) + ends))];

        // One that ends in a '\' stands in brackets: at the end of an argument, what writes VSTest's command line puts one
        // more after it, and the mark that closes the argument is read as a character of it.
        string Whole(string filter) => ends.Length == 0 && filter.EndsWith('\\') ? $"({filter})" : filter;
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test) => DotnetOptions.ListedAs(test);

    /// <summary>
    /// The class a fully qualified name is of: what stands before its last dot outside brackets and quotation marks, since
    /// a name may hold a test's arguments and they may hold dots; the whole name where it holds none. A character among
    /// the arguments stands in apostrophes, whatever it is - a bracket, a quotation mark -, one written after a <c>\</c> where it is one of
    /// those C# writes so; an apostrophe of a text no one quoted, as a name given to an argument, is one of its characters.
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

                // '(' or '\'': gone past whole, so what it is opens and closes nothing. One of two characters or more is one a '\' begins.
                case '\'' when !quoted && depth > 0 && at + 2 < name.Length && (name[at + 1] == '\\' ? name.IndexOf('\'', at + 3) : name[at + 2] == '\'' ? at + 2 : -1) is > 0 and var end:
                    at = end;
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

    /// <summary>
    /// The assemblies <c>dotnet test</c> would run, each with what its project gives VSTest, and how many tests it shows of
    /// them all: refused where what it says it runs and what the projects say are not the same assemblies.
    /// </summary>
    private static async Task<(IReadOnlyList<VstestAssembly> Assemblies, int Shown)> AssembliesAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        var listing = DotnetOptions.InEnglish(tests.Command with { Arguments = DotnetTest.Added(tests.Command.Arguments, tests.Files, tests.Start, List) });
        var answer = await tests.Ask(VstestAssembly.Asking(tests, listing), cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted($"dotnet test {List} failed: {answer.Said}");
        }

        var lines = LineEnds.Lines(answer.Output);
        var run = lines
            .Select(line => AssemblyLine.Match(line))
            .Where(line => line.Success)
            .Select(line => (File: line.Groups["assembly"].Value, Framework: line.Groups["framework"].Value))
            .ToHashSet();

        if (run.Count == 0)
        {
            throw Unlisted($"dotnet test {List} named no test assembly, so nothing says the leg's build is there");
        }

        var assemblies = VstestAssembly.Said(tests);

        if (assemblies.FirstOrDefault(assembly => !run.Contains((assembly.File, assembly.Framework))) is { } unrun)
        {
            throw Unlisted($"dotnet test {List} did not say it runs '{unrun.File}' ({unrun.Framework}), which its project gives VSTest");
        }

        run.ExceptWith(assemblies.Select(assembly => (assembly.File, assembly.Framework)));

        if (run.Count > 0)
        {
            var (file, framework) = run.MinBy(assembly => assembly.File, StringComparer.Ordinal);

            throw Unlisted(
                $"dotnet test {List} says it runs '{file}' ({framework}), and its project did not say what it gives VSTest, so its tests "
                + $"could not be listed as they would run: the listing asks it by {VstestAssembly.Variable}, which something sets "
                + "instead. Have what sets it import the file it named before");
        }

        return (assemblies, lines.Count(IsTest));
    }

    /// <summary>
    /// The fully qualified names of what is chosen of <paramref name="assembly"/>, each once, by what VSTest writes to
    /// <paramref name="written"/>. It writes none only where it shows none as well.
    /// </summary>
    private static async Task<IReadOnlyList<string>> NamesAsync(
        SplitTests tests,
        VstestAssembly assembly,
        IReadOnlyList<string> after,
        string written,
        CancellationToken cancellationToken)
    {
        var answer = await AskAsync("--ListFullyQualifiedTests", $"--ListTestsTargetPath:{written}").ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Wrote(written))
        {
            throw Unlisted($"dotnet vstest could not name the tests of '{assembly.File}': {answer.Said}");
        }

        IReadOnlyList<string> names = [.. LineEnds.Lines(tests.ReadText(written)).Where(line => line.Length > 0).Distinct(StringComparer.Ordinal)];

        if (names.Count > 0)
        {
            return names;
        }

        var shown = await AskAsync("--ListTests").ConfigureAwait(false);
        var count = LineEnds.Lines(shown.Output).Count(IsTest);

        return (shown.ExitCode, count) == (0, 0)
            ? names
            : throw Unlisted(
                $"dotnet vstest named no test of '{assembly.File}', and "
                + (count > 0 ? $"shows {ReportText.Counted(count, "test")} of it" : $"could not show that it has none: {shown.Said}"));

        Task<ShardAnswer> AskAsync(params IReadOnlyList<string> asked)
        {
            IReadOnlyList<string> settings = after.Count > 0 ? [DotnetOptions.Ends, .. after] : [];

            return tests.Ask(DotnetOptions.InEnglish(tests.Command with { Arguments = ["vstest", .. assembly.Given(), .. asked, .. settings] }), cancellationToken);
        }
    }

    /// <summary>Whether <paramref name="line"/> of a listing is a test, as VSTest shows one.</summary>
    private static bool IsTest(string line) => line.StartsWith("    ", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(line);

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, $"{why}. No test was run.");

    /// <summary>
    /// <paramref name="run"/> with its filter, reporting each test into its own results directory: last of dotnet's own
    /// arguments, as it reads them (<see cref="DotnetTest.Added"/>).
    /// </summary>
    private static ShardRun Reported(SplitTests tests, ShardRun run, string filter)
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

        return run with { Command = run.Command with { Arguments = DotnetTest.Added(kept, tests.Files, tests.Start, added) } };
    }

    /// <summary>Whether a logger is the one that writes a TRX.</summary>
    private static bool IsTrx(string logger) => string.Equals(logger.Split(';')[0].Trim(), Trx, StringComparison.OrdinalIgnoreCase);

    /// <summary>What the TRX logger that writes - the last, where there are several - is given as <paramref name="name"/>, where it is.</summary>
    private static string? ReportNamed(IReadOnlyList<string> own, string name)
        => DotnetOptions.Values(own, Loggers).LastOrDefault(IsTrx) is { } logger ? DotnetTest.LoggerParameter(logger, name) : null;

    /// <summary>
    /// <paramref name="name"/> as a filter's value that is read as itself: what VSTest reads specially after a <c>\</c>, and
    /// then what MSBuild does as its <c>%XX</c>. Where a <c>\</c> stands before a quotation mark, one fewer than twice as many:
    /// what <c>dotnet test</c> writes VSTest's command line by (MSBuild's <c>CommandLineBuilder</c>) puts one <c>\</c> more
    /// before the first of them and one before the mark, and a program reads each two before a mark as one, and an odd one
    /// left as the mark's own; two written as they are, the mark is lost and no test is matched. Measured with the .NET SDK
    /// 11.0.101 and VSTest 18.12.0, on Windows and Linux.
    /// </summary>
    private static string Escaped(string name)
    {
        var escaped = new StringBuilder(name.Length);
        var before = 0;

        foreach (var character in name)
        {
            if (character == '"' && before > 0)
            {
                escaped.Append('\\', (2 * before) - 1);
            }

            before = character == '\\' ? before + 1 : 0;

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
}
