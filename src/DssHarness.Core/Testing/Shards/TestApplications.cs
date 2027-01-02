using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Test applications that run their own tests - of Microsoft.Testing.Platform, or of xUnit v3's own runner: how each is
/// asked which tests its arguments choose, with the class each is of, and how they are given them. What the platform's
/// <c>dotnet test</c> and xUnit's executable share.
/// </summary>
/// <remarks>
/// <para>
/// Measured with Microsoft.Testing.Platform 2.5.1 and xUnit v3 4.0.2. <c>--list-tests json</c> says
/// each test's id and class; a platform of version 1 takes no value there and exits 5, and is refused, naming the least. xUnit v3's own listing ends on Linux (Ubuntu 24.04, .NET SDK 10.0.115)
/// with the terminal's reset, <c>ESC [ 0 m</c>, on a line of its own - on Windows it goes through the console and reaches
/// no pipe - so a listing is read as the one JSON value it begins with (<see cref="Read"/>). A file of arguments, named
/// after <c>@</c>, takes any number of them, a line each; where they are ids, one no such line holds - a quotation mark in
/// it, as NUnit's id of a case given a text has - is given on the command line (<see cref="LineOf"/>), and one the platform
/// reads as something else there too - an option, another file of arguments - is refused as they are listed
/// (<see cref="RefuseUnreadIds"/>).
/// </para>
/// <para>
/// xUnit v3 takes the classes to run, or the methods, by name. Several of either run the tests of any, and beside any other
/// of its simple filters they run only what that chooses too; its queries and its VSTest filter go with none of those. Any
/// application takes its tests by id (<see cref="ById"/>), and keeps only those its other filters choose too. An id holds
/// for the build that listed it, and, of a theory's row, for the data it was made of: one made of a new GUID, the time or a
/// random value is another in each process. So they are given by name wherever they can be.
/// </para>
/// </remarks>
internal static class TestApplications
{
    /// <summary>The option that gives an application its tests by their ids, which every application takes.</summary>
    public const string ById = "--filter-uid";

    /// <summary>The option that gives xUnit v3 its tests by their classes.</summary>
    public const string ByClass = "--filter-class";

    /// <summary>The option that gives xUnit v3 its tests by their methods, each with its class.</summary>
    public const string ByMethod = "--filter-method";

    /// <summary>What an application exits with where it is given none of its tests, or runs none.</summary>
    public const int NoTests = 8;

    /// <summary>The variable that says which exit codes an application passes over, in place of <see cref="IgnoredCodes"/> wherever it is not empty.</summary>
    private const string IgnoredVariable = "TESTINGPLATFORM_EXITCODE_IGNORE";

    /// <summary>The option that says it.</summary>
    private const string IgnoredCodes = "--ignore-exit-code";

    /// <summary>The least platform here that lists as JSON, read of its code, as a refusal names it.</summary>
    private const string ListsAsJson = "Microsoft.Testing.Platform 2.3.3";

    /// <summary>The option that chooses tests by their path in the platform's tree of them, which goes with none that gives their ids.</summary>
    private const string ByTree = "--treenode-filter";

    /// <summary>xUnit v3's filters that go with none of those that name a class or a method.</summary>
    private static readonly string[] OtherFilters = ["--filter", "--filter-query"];

    /// <summary>The reports an application may write of each test, as each is asked for: xUnit v3's own, then the platform's extension's.</summary>
    public static IReadOnlyList<string> Reports { get; } = ["--report-xunit-trx", "--report-trx"];

    /// <summary>The options that name a report's file, which every application of a leg would be given alike.</summary>
    private static readonly string[] ReportNames = [.. Reports.Select(report => report + "-filename")];

    /// <summary>
    /// The options that decide how a shard is run, or that no shard can be run with: told of the command's own arguments,
    /// and of no configuration file.
    /// </summary>
    private static readonly string[] Deciding = [IgnoredCodes, DotnetOptions.MinimumExpected, ByTree, .. OtherFilters, .. ReportNames];

    /// <summary>
    /// Why the applications cannot be run in shards as they are given their arguments, to end a sentence; null where they
    /// can. What each application reads is read as the platform reads an option (<see cref="Asks"/>); what the program that
    /// starts them keeps of its own - <c>dotnet test</c>'s, which it hands each application itself - by its own spelling.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="own">What the program that starts the applications keeps of its arguments; none where each is started by itself.</param>
    /// <param name="handed">What each application reads, each word as it reads it (<see cref="DotnetTest.ApplicationGiven"/>).</param>
    /// <param name="writtenUnder">
    /// The results directory the applications write under, as it is spelt, with where it is read from - of <c>dotnet test</c>,
    /// its one owner's (<see cref="DotnetTest.ResultsDirectoryGiven"/>) - where the tests start where that is not known;
    /// <see langword="null"/> where none is given.
    /// </param>
    public static string? Problem(SplitTests tests, IReadOnlyList<string> own, IReadOnlyList<string> handed, (string Spelt, string? From)? writtenUnder)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(own);

        return ListingProblem(own, handed)
            ?? (writtenUnder is { } directory ? ShardReports.Apart(tests, directory.Spelt, directory.From) : null)
            ?? ReportNamesIn(handed)
                .Select(name => ShardReports.Apart(tests, name, writtenUnder is { } under ? ShardReports.At(tests, under.Spelt, under.From) : tests.Results))
                .FirstOrDefault(problem => problem is not null);
    }

    /// <summary>
    /// Why the applications cannot be listed as they are given their arguments, to say which tests they hold: what refuses
    /// their shards (<see cref="Problem"/>) but where their reports are written, which a listing writes none of; null where
    /// they can.
    /// </summary>
    /// <param name="own">What the program that starts the applications keeps of its arguments; none where each is started by itself.</param>
    /// <param name="handed">What each application reads, each word as it reads it (<see cref="DotnetTest.ApplicationGiven"/>).</param>
    public static string? ListingProblem(IReadOnlyList<string> own, IReadOnlyList<string> handed)
    {
        ArgumentNullException.ThrowIfNull(own);

        return Asks(handed, ById) ? $"its args give '{ById}', which is how each shard is given its tests"
            : Asks(handed, ByTree) ? $"its args give '{ByTree}', beside which the platform takes no test by its id, as a shard may be given its tests"
            : own.Any(argument => DotnetOptions.Is(argument, DotnetOptions.MinimumExpected)) || Asks(handed, DotnetOptions.MinimumExpected)
                ? $"its args give '{DotnetOptions.MinimumExpected}', a count of all the tests, of which each shard runs some"
                : null;
    }

    /// <summary>
    /// Whether <paramref name="handed"/>, what an application reads, gives it <paramref name="option"/>, in every spelling the
    /// platform reads one by: one dash or two, in any case, alone or with its value after a <c>=</c> or <c>:</c>
    /// (<see cref="DotnetTest.IsOption"/>).
    /// </summary>
    private static bool Asks(IReadOnlyList<string> handed, string option)
        => handed.Any(word => DotnetTest.IsOption(word, option.TrimStart('-')));

    /// <summary>
    /// What <paramref name="arguments"/> name a report's file by, of either of <see cref="ReportNames"/>, in every spelling
    /// the platform reads an option by (<see cref="DotnetTest.OptionValues"/>).
    /// </summary>
    private static IEnumerable<string> ReportNamesIn(IReadOnlyList<string> arguments)
        => ReportNames.SelectMany(name => DotnetTest.OptionValues(arguments, name.TrimStart('-')));

    /// <summary>
    /// <paramref name="arguments"/> as a listing is given them: without the options that have an application write a report,
    /// in every spelling the platform reads one by (<see cref="DotnetTest.OptionName"/>), and their values - read as they
    /// are read (<see cref="DotnetTest.Words"/>), so one a response file holds is left out too: that file is given as the
    /// words it holds but those, and one that holds none of them is given as it is named; one that gives no word where it
    /// is named - it holds none, or it is named again later, where its words stand - is left out there. But one whose files
    /// reach a file named again later is never given as it is named, though it holds none: read so, it gives that file's
    /// words again where they do not stand - a report's option among them, where they hold one - so it is given as the
    /// words that stand under it but those. A word that names a response file is never an option's value: the platform
    /// reads it as the file's words. A listing has nothing to report, and the platform's TRX extension refuses the two
    /// together.
    /// </summary>
    /// <param name="arguments">A run's arguments.</param>
    /// <param name="fileSystem">What a response file is read through.</param>
    /// <param name="start">Where a <c>dotnet test</c> starts; <see langword="null"/> where they are an application's.</param>
    /// <param name="applicationsStart">Where the applications start, whole; <see langword="null"/> where that is not known.</param>
    /// <param name="own">Whether they are a <c>dotnet test</c>'s, read as it reads them; an application's where not.</param>
    public static IReadOnlyList<string> Listing(IReadOnlyList<string> arguments, IFileSystem fileSystem, string? start, string? applicationsStart, bool own)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        // Each word read a step, by its place or in turn (Work.Looked): so the work below is counted as what it looks at,
        // however it looks, and is linear in the arguments and their words.
        var read = DotnetTest.Words(arguments, fileSystem, start, applicationsStart, own);
        var words = Work.Looked(read.Each);
        var kept = new bool[words.Count];
        var reports = false;

        for (var at = 0; at < words.Count; at++)
        {
            var text = words[at].Text;

            if (text.StartsWith('@'))
            {
                reports = false;
            }
            else if (text.StartsWith('-'))
            {
                reports = DotnetTest.OptionName(text) is { } name && name.StartsWith(DotnetTest.ReportOptionsName, StringComparison.OrdinalIgnoreCase);
            }

            kept[at] = !reports;
        }

        // The words of each argument, by an index of them made in one pass: each argument's are asked once, a step each.
        var byArgument = new List<int>?[arguments.Count];

        for (var at = 0; at < words.Count; at++)
        {
            (byArgument[words[at].From] ??= []).Add(at);
        }

        var listing = new List<string>();

        for (var from = 0; from < arguments.Count; from++)
        {
            Work.Step();
            IReadOnlyList<int> of = byArgument[from] ?? [];

            // One that gives no word is left out: a response file that holds none, or one named again later, whose words
            // stand there (DotnetTest.Words) - with what of them a listing is given.
            if (of.Count == 0)
            {
                continue;
            }

            // As it is named only where all it gives so stands under it: one whose files reach a file named again later,
            // whose words stand there, would give them here again, a report's option they hold among them.
            if (read.Whole[from] && Work.Each(of).All(at => kept[at]))
            {
                listing.Add(arguments[from]);
            }
            else
            {
                listing.AddRange(of.Where(at => kept[at]).Select(at => words[at].Text));
            }
        }

        return listing;
    }

    /// <summary>Lists what <paramref name="arguments"/> choose of <paramref name="applications"/>, none of it run, a class of them a unit.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="applications">Every application the leg's command runs.</param>
    /// <param name="arguments">What each is given.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">
    /// One could not list them, or not by the class each is of or as they would run; or they cannot all report them.
    /// </exception>
    public static async Task<TestListing> ListAsync(
        SplitTests tests,
        IReadOnlyList<TestApplication> applications,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(applications);

        // Each argument as each application reads it: a response file it names by its words. Its options are read of that,
        // in every spelling the platform reads one by; the arguments themselves are what it is given.
        var read = DotnetTest.ApplicationGiven(arguments, tests.Files, tests.ApplicationsStart);
        IReadOnlyList<string> handed = [.. read.Select(word => word.Text)];

        // Wherever its name is asked: by the arguments, or a response file they name, as each application reads it. A
        // configuration file that names it is refused for any number of applications (RefuseConfigured).
        DotnetOptions.RefuseOneReportOf(
            DotnetTest.OneFileReports(read)
                .Where(report => ReportNames.Any(name => DotnetTest.IsOption(report.Option.Text, name.TrimStart('-'))))
                .Select(report => ((string Name, string Said)?)(report.Name, report.Said))
                .LastOrDefault(),
            applications.Count);

        var listed = new List<(TestApplication Application, IReadOnlyList<ApplicationTest> Tests)>();
        var offered = new List<IReadOnlySet<string>>();

        foreach (var application in applications)
        {
            RefuseConfigured(tests, application, handed);

            var found = await FindAsync(tests, application, arguments, cancellationToken).ConfigureAwait(false);

            if (application.Shown is { } shown && shown != found.Count)
            {
                throw Unlisted(
                    $"dotnet test lists {ReportText.Counted(shown, "test")} of '{application.Path}', which by itself lists {found.Count}: its "
                    + "project gives it arguments or an environment of its own, or its tests are others each time they are listed. Give "
                    + "what chooses its tests in the invocation");
            }

            listed.Add((application, found));

            var said = await AskAsync(tests, application, ["--help"], cancellationToken).ConfigureAwait(false);

            offered.Add(LineEnds.Lines(said.Output).Select(line => line.TrimStart().Split(' ')[0]).ToHashSet(StringComparer.Ordinal));
        }

        var given = GivenBy(handed, offered, listed.SelectMany(application => application.Tests));

        if (given == ById)
        {
            foreach (var (application, found) in listed)
            {
                RefuseUnreadIds(application, found);
                RefuseOtherIds(application, found, await FindAsync(tests, application, arguments, cancellationToken).ConfigureAwait(false));
            }
        }

        IReadOnlyList<string> report = ReportOf(handed, offered) is { } asked ? [asked] : [];

        var alone = AloneBy(given, handed, offered, listed.SelectMany(application => application.Tests));

        // Which never run beside each other no listing says: read of each application's own assembly.
        var marks = listed.Select(application => (application.Tests, Read: DotnetMarks.Read(tests, application.Application.Path, tests.Start))).ToList();

        return new TestListing(
            UnitsOf(
                listed.SelectMany(application => application.Tests),
                given,
                alone,
                [.. marks.Where(assembly => assembly.Read.Marks is not null).Select(assembly => (assembly.Read.Marks!, assembly.Tests.Select(test => test.Class!)))]),
            [given, alone ?? given, .. report])
        {
            OneAtATime = marks.Select(assembly => assembly.Read.Unread).FirstOrDefault(unread => unread is not null) ?? OneWorker.OfApplication(tests, handed, tests.ApplicationsStart),
            MayBeGone = "a theory whose data is made anew each time - of a new GUID, the time, a random value - may have had other rows when it ran",
        };
    }

    /// <summary>
    /// The tests <paramref name="json"/> lists as xUnit's own runner lists them, or null where it is no such listing, with why
    /// (<see cref="Unread"/>); <see langword="null"/> where it lists none.
    /// </summary>
    /// <param name="json">What it wrote.</param>
    /// <param name="named">The application, as a refusal names it.</param>
    /// <param name="explicitly">The value its arguments give its option for explicit tests, where they do.</param>
    /// <exception cref="HarnessException">A test of it is of no class.</exception>
    public static (IReadOnlyList<ApplicationTest>? Listed, string? Unread) ReadXunit(string json, string named, string? explicitly)
    {
        var (listed, unread) = Read(json, root => OfXunit(root, explicitly));

        return (listed is { } tests ? Classed(tests, named) : null, unread);
    }

    /// <summary>
    /// The tests <paramref name="json"/> lists as Microsoft.Testing.Platform lists them (<c>--list-tests json</c>), or null
    /// where it is no such listing, with why (<see cref="Unread"/>); <see langword="null"/> where it lists none.
    /// </summary>
    /// <param name="json">What it wrote.</param>
    /// <param name="named">The application, as a refusal names it.</param>
    /// <exception cref="HarnessException">A test of it is of no class.</exception>
    public static (IReadOnlyList<ApplicationTest>? Listed, string? Unread) ReadPlatform(string json, string named)
    {
        var (listed, unread) = Read(json, OfPlatform);

        return (listed is { } tests ? Classed(tests, named) : null, unread);
    }

    /// <summary>The units of <paramref name="tests"/>: a class each, over every application it is in.</summary>
    /// <param name="tests">The tests of every application, each of a class.</param>
    /// <param name="given">The option they are given by: their classes, their methods, or any other by their ids.</param>
    /// <param name="alone">The option one of them is given by with no other of its class (<see cref="AloneBy"/>); <see langword="null"/> where none can be.</param>
    /// <param name="marks">What each application's own assembly says of its classes (<see cref="DotnetClasses.Of"/>).</param>
    public static IReadOnlyList<TestUnit> UnitsOf(IEnumerable<ApplicationTest> tests, string given, string? alone, IReadOnlyList<(DotnetMarks Marks, IEnumerable<string> Classes)>? marks = null)
        => DotnetClasses.Of(tests.Select(test => (test.Class!, new ListedTest(test.Full, NameBy(test, given)) { Off = test.Off, Alone = alone is null ? null : NameBy(test, alone) })), marks);

    /// <summary>
    /// A run given <paramref name="units"/> in a file after <paramref name="arguments"/>, and asked for the
    /// report its applications write; and one more for as many of those no line of that file holds (<see cref="LineOf"/>),
    /// given on the command line, as fit on none before it. An application given none of its tests, or whose tests are each
    /// skipped, may exit <see cref="NoTests"/> over it, which is passed over: what a shard did not report is caught by its
    /// name.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="listing">Their listing (<see cref="ListAsync"/>).</param>
    /// <param name="units">The units.</param>
    /// <param name="next">Makes a run.</param>
    /// <param name="arguments">What a run is given before them.</param>
    /// <param name="handed">What each application reads of them, each word as it reads it (<see cref="DotnetTest.ApplicationGiven"/>).</param>
    /// <exception cref="HarnessException">No command line holds one of those given there.</exception>
    public static IReadOnlyList<ShardRun> Given(SplitTests tests, TestListing listing, IEnumerable<TestUnit> units, Func<ShardRun> next, Func<ShardRun, IReadOnlyList<string>> arguments, IReadOnlyList<string> handed)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(arguments);

        // Its options that name a class and a method choose only what both do, so where any unit is a part, all are given as its tests are.
        IReadOnlyList<TestUnit> dealt = [.. units];
        var parts = dealt.Any(unit => unit.Part);
        var given = listing.About[parts ? 1 : 0];
        var told = dealt.SelectMany(unit => unit.Tests).Select(test => parts ? test.Alone! : test.Given).Distinct(StringComparer.Ordinal).ToLookup(name => given != ById || LineOf(name) is not null);
        var lines = told[true].Select(name => given == ById ? LineOf(name)! : name).ToList();
        var beside = GivenText.Divide(told[false], GivenText.LengthOf, GivenText.LengthOf(given), out var tooLong, GivenText.RoomOf(tests.Command))
            ?? throw new HarnessException(
                HarnessExit.CommandFailed,
                $"A command line does not hold the test '{ReportText.Printable(tooLong!)}', which no file of arguments does either, so its application cannot be given it. No test was run.");
        var ignoring = Ignoring(tests, handed);

        // Those in the file are all in the first run.
        return
        [
            .. (beside.Count == 0 ? [[]] : beside).Select((names, at) =>
            {
                var run = next();
                IReadOnlyList<string> file = [];

                if (at == 0 && lines.Count > 0)
                {
                    tests.Write(run.Given, string.Concat(lines.Prepend(given).Select(line => line + "\n")), CancellationToken.None);
                    file = ["@" + run.Given];
                }

                return run with
                {
                    Command = run.Command with
                    {
                        Arguments = [.. arguments(run), .. file, .. names.Count == 0 ? [] : names.Prepend(given), .. listing.About.Skip(2)],
                        Environment = new EnvironmentVariables(run.Command.Environment) { [IgnoredVariable] = ignoring },
                    },
                };
            }),
        ];
    }

    /// <summary>
    /// The codes the applications pass over: those of the variable where it is set and not empty, else of the option, in
    /// every spelling an application reads it by (<see cref="DotnetTest.OptionValues"/>), and the one an application that
    /// runs none of its tests exits with.
    /// </summary>
    private static string Ignoring(SplitTests tests, IReadOnlyList<string> handed)
    {
        IEnumerable<string> given = tests.Variable(IgnoredVariable) is { Length: > 0 } variable
            ? [variable]
            : DotnetTest.OptionValues(handed, IgnoredCodes.TrimStart('-'));

        return string.Join(
            ';',
            given
                .SelectMany(codes => codes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Append(NoTests.ToString(CultureInfo.InvariantCulture))
                .Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// Refuses an application whose configuration file (<see cref="TestingPlatformConfiguration"/>) decides how a shard is
    /// run, as the command would be refused for the same. An option it turns on (<see cref="Deciding"/>): as it would be
    /// refused, or allowed for, were it in the command - the exit codes it passes over among them, in whose place
    /// <see cref="IgnoredVariable"/> is read, which a shard needs; one the arguments give too, or the variable, is not read
    /// there. A variable it sets (<see cref="TestingPlatformConfiguration.VariablesSection"/>), whatever its name: the
    /// platform sets each on the process that runs the tests, and no list of names is kept; the invocation's <c>env</c> is
    /// where a variable goes. A file that is no JSON object is refused too; one reached through a link, which a process of the
    /// leg's tests may have put there, is the leg's own work, and one the disk would not give a file failure the harness met,
    /// each in the code the one owner of a failure in a leg's place gives it (<see cref="KnownCauses.InALegsPlace"/>).
    /// </summary>
    private static void RefuseConfigured(SplitTests tests, TestApplication application, IReadOnlyList<string> handed)
    {
        var named = DotnetTest.OptionValues(handed, DotnetOptions.ConfigFileName).LastOrDefault() ?? TestingPlatformConfiguration.Beside(application.Path);

        // As the application reads it: from where it starts, where that is known (SplitTests.StartOf).
        if (SpeltPath.Whole(named, tests.StartOf(application.Path) ?? (Path.IsPathFullyQualified(named) ? named : null)) is not { } file || !tests.Files.IsFileOrUnlooked(file))
        {
            return;
        }

        try
        {
            var held = TestingPlatformConfiguration.Read(tests.Files, tests.Tree, file, PathCase.ComparisonOf(PathCase.In(tests.Files, tests.Tree)));
            var entries = TestingPlatformConfiguration.Entries(held);

            if (entries.Any(entry => string.Equals(entry.Section, TestingPlatformConfiguration.VariablesSection, StringComparison.OrdinalIgnoreCase)))
            {
                // No list of variable names is kept: any of them reaches the process that runs the tests, and on 2.3.3 the exit
                // codes passed over are that process's own to say.
                throw Unlisted(
                    $"'{file}' gives '{application.Path}' environment variables in its '{TestingPlatformConfiguration.VariablesSection}', a section "
                    + "the platform reads: every variable in it reaches the process that runs the tests, where it may decide "
                    + "how they run in shards, which is read of the leg's command alone. Give them in the invocation's env instead");
            }

            var configured = entries
                .Where(entry => entry.On && string.Equals(entry.Section, TestingPlatformConfiguration.OptionsSection, StringComparison.OrdinalIgnoreCase))
                .Select(entry => $"--{entry.Name}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            if (Deciding.FirstOrDefault(option => configured.Contains(option) && !IsGiven(option)) is { } decides)
            {
                throw Unlisted(
                    $"'{file}' gives '{application.Path}' its {decides}, which decides how its tests can run in shards and is read of the "
                    + "leg's command alone. Give it in the invocation instead");
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A link on the way is the leg's own work, a file the disk would not give a failure the harness met, each in the code
            // the one owner of a failure in a leg's place gives it; one that is none the platform reads is the work's failing, as
            // any other refusal here is.
            throw KnownCauses.InALegsPlace(ex, why => UnlistedWords(ConfigurationUnread(file, application, why)));
        }
        catch (JsonException ex)
        {
            throw Unlisted(ConfigurationUnread(file, application, ex.Message));
        }

        bool IsGiven(string option)
            => Asks(handed, option) || (option == IgnoredCodes && tests.Variable(IgnoredVariable) is { Length: > 0 });
    }

    /// <summary>
    /// The tests <paramref name="arguments"/> choose of <paramref name="application"/>, none of them run.
    /// </summary>
    private static async Task<IReadOnlyList<ApplicationTest>> FindAsync(
        SplitTests tests,
        TestApplication application,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var listing = Listing(arguments, tests.Files, null, tests.StartOf(application.Path), own: false);
        var json = await AskAsync(tests, application, [.. listing, "--list-tests", "json"], cancellationToken).ConfigureAwait(false);

        // None chosen is an answer, which it exits 8 over, and a listing of none.
        if (json.ExitCode is 0 or NoTests && ReadPlatform(json.Output, application.Path).Listed is { } listed)
        {
            return listed;
        }

        throw new HarnessException(
            HarnessExit.CommandFailed,
            $"'{application.Path}' cannot list its tests as JSON, which says the class each is of: {json.Said}. No test was run. "
            + $"{ListsAsJson} can, which xUnit v3 4.0 brings: give its project that or a later one.");
    }

    /// <summary>Asks <paramref name="application"/> something, what it says in English.</summary>
    private static Task<ShardAnswer> AskAsync(SplitTests tests, TestApplication application, IReadOnlyList<string> asked, CancellationToken cancellationToken)
        => tests.Ask(
            DotnetOptions.InEnglish(application.Starting with { Arguments = [.. application.Starting.Arguments, .. asked] }),
            cancellationToken);

    /// <summary>
    /// The option every application is given its tests by: their classes, else their methods, else their ids - the first
    /// that each of them takes, that the command neither gives itself, which would have it choose more, nor gives a filter
    /// that goes with none by name, and whose every name is read as itself.
    /// </summary>
    private static string GivenBy(IReadOnlyList<string> handed, IReadOnlyList<IReadOnlySet<string>> offered, IEnumerable<ApplicationTest> tests)
        => OtherFilters.Any(filter => Asks(handed, filter))
            ? ById
            : new[] { ByClass, ByMethod }.FirstOrDefault(option =>
                !Asks(handed, option)
                    && offered.All(options => options.Contains(option))
                    && tests.All(test => NameBy(test, option).All(IsPlain)))
                ?? ById;

    /// <summary>
    /// The option a test is given by with no other of its class but the rows of one theory, where a unit is run in part
    /// (<see cref="ListedTest.Alone"/>): that all are given by, where it is no class's; else their methods, where each is read
    /// as itself. <see langword="null"/> where a class is the least they are given by: an id holds for the one process that
    /// listed it where a theory's data is made anew, so none is given by it where a class's name could be.
    /// </summary>
    private static string? AloneBy(string given, IReadOnlyList<string> handed, IReadOnlyList<IReadOnlySet<string>> offered, IEnumerable<ApplicationTest> tests)
        => given != ByClass ? given
            : !Asks(handed, ByMethod) && offered.All(options => options.Contains(ByMethod)) && tests.All(test => NameBy(test, ByMethod).All(IsPlain)) ? ByMethod
            : null;

    /// <summary>Whether a character is read as itself in a name: never a <c>*</c>, which stands for any text, nor what a line of a file of arguments is divided at.</summary>
    private static bool IsPlain(char character) => char.IsLetterOrDigit(character) || character is '.' or '+' or '_';

    private static string NameBy(ApplicationTest test, string given)
        => given switch
        {
            ByClass => test.Class!,
            ByMethod => test.Full,
            _ => test.Id,
        };

    /// <summary>
    /// Refuses tests whose ids the platform reads as something else however they are given. Its parser
    /// (<c>CommandLine/CommandLineParser.cs</c>, read of 2.5.1 and 2.5.3) takes the blanks off both ends of an option's
    /// value, and the quotation marks or apostrophes off one that begins and ends with them; takes a word that begins with
    /// <c>-</c> for an option of its own wherever it stands, and reads the file a word that begins with <c>@</c> names in its
    /// place - and it honours no <c>--</c>. Every other id it takes as it stands on the command line, and of a file of
    /// arguments as <see cref="LineOf"/> says.
    /// </summary>
    private static void RefuseUnreadIds(TestApplication application, IReadOnlyList<ApplicationTest> listed)
    {
        IReadOnlyList<string> unread = [.. listed.Select(test => test.Id).Where(id => !IsReadAsItself(id)).Distinct(StringComparer.Ordinal)];

        if (unread.Count > 0)
        {
            throw Unlisted(
                $"'{application.Path}' takes its tests by their ids, and lists some that it would read as no id - one that is empty, "
                + "begins with '-' or '@', begins or ends with a blank, stands between two quotation marks or two apostrophes, or holds a null character, is read as "
                + $"something else: {string.Join(", ", unread.Select(ReportText.Quoted))}");
        }
    }

    /// <summary>Whether the platform reads <paramref name="id"/>, given as an option's value, as itself (<see cref="RefuseUnreadIds"/>).</summary>
    private static bool IsReadAsItself(string id)
        => id.Length > 0 && id[0] is not ('-' or '@') && !char.IsWhiteSpace(id[0]) && !char.IsWhiteSpace(id[^1]) && !(id[0] is '"' or '\'' && id[^1] == id[0]) && !id.Contains('\0', StringComparison.Ordinal);

    /// <summary>
    /// The line of a file of arguments the platform reads as <paramref name="id"/>, one <see cref="IsReadAsItself"/>; null where none is, which is given on the command line. Its reader of one
    /// (<c>ResponseFileHelper.cs</c>, read of 2.5.1 and 2.5.3) reads each line of the text apart, passes over one that begins
    /// with <c>#</c>, divides one at each blank outside a pair of <c>"</c>, and takes every <c>"</c> away.
    /// </summary>
    private static string? LineOf(string id)
        => id.AsSpan().IndexOfAny('"', '\r', '\n') >= 0 ? null : id[0] == '#' || id.Any(char.IsWhiteSpace) ? $"\"{id}\"" : id;

    /// <summary>Refuses tests whose ids, listed again, are others, which no process given the first ones would run.</summary>
    private static void RefuseOtherIds(TestApplication application, IReadOnlyList<ApplicationTest> listed, IReadOnlyList<ApplicationTest> again)
    {
        var ids = again.Select(test => test.Id).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> others = [.. listed.Where(test => !ids.Contains(test.Id)).Select(test => test.Full).Distinct(StringComparer.Ordinal)];

        if (others.Count > 0)
        {
            throw Unlisted(
                $"'{application.Path}' takes its tests by their ids, and gives some of them others each time it is started, so a shard "
                + $"would run none of them: {string.Join(", ", others.Select(ReportText.Printable))}. Their data is made anew each time - "
                + "of a new GUID, the time, a random value: give them data that stays the same");
        }
    }

    /// <summary>
    /// The first report every application can write of each test, by the options each says it takes - <see langword="null"/>
    /// where <paramref name="handed"/>, what the applications read, asks for one already, in any spelling the platform reads (<see cref="Asks"/>).
    /// </summary>
    private static string? ReportOf(IReadOnlyList<string> handed, IReadOnlyList<IReadOnlySet<string>> offered)
        => Reports.Any(report => Asks(handed, report))
            ? null
            : Reports.FirstOrDefault(report => offered.All(options => options.Contains(report)))
                ?? throw new HarnessException(
                    HarnessExit.CommandFailed,
                    "The leg's test applications write no report of each test that every one of them writes alike - "
                    + $"{Reports[0]}, which xUnit v3 writes, or {Reports[1]} - so nothing would say which tests a shard ran. No test was "
                    + "run. Add the Microsoft.Testing.Extensions.TrxReport package to each of them.");

    private static IReadOnlyList<ApplicationTest> Classed(IReadOnlyList<ApplicationTest> tests, string named)
        => tests.FirstOrDefault(test => test.Class is null) is { } classless
            ? throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{named}' does not say the class its test '{classless.Shown}' is of, which its tests are split by. No test was run.")
            : tests;

    /// <summary>
    /// What <paramref name="json"/> lists - the one JSON value it begins with, wherever that ends - or null where it is no
    /// listing of the form <paramref name="tests"/> reads, and then why (<see cref="Unread"/>): a listing is refused for
    /// what it is, never in silence. What the runner wrote after its listing may be nothing but whitespace and the sequences
    /// that set a terminal back (<see cref="Beyond"/>): xUnit v3's own runner ends its listing on Linux with one,
    /// <c>ESC [ 0 m</c>, which on Windows goes through the console and reaches the pipe as nothing. Anything else after a
    /// listing is refused, and said.
    /// </summary>
    /// <param name="json">What a runner wrote, whole.</param>
    /// <param name="tests">The form its listing has.</param>
    private static (IReadOnlyList<ApplicationTest>? Listed, string? Unread) Read(string json, Func<JsonPart, IEnumerable<ApplicationTest>?> tests)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            var reader = new Utf8JsonReader(bytes, JsonDepth.Reader);

            if (!reader.Read())
            {
                return (null, "is no JSON the reader takes: it said nothing");
            }

            var begun = (int)reader.TokenStartIndex;
            reader.Skip();
            var document = JsonDepth.ParseDocument(bytes.AsMemory(begun, (int)reader.BytesConsumed - begun));

            if (Beyond(bytes[(int)reader.BytesConsumed..]) is { } said)
            {
                return (null, $"is no JSON whole: after its listing it also says '{said}'");
            }

            return tests(document.RootElement) is { } listed ? ([.. listed], null) : (null, "is no array of tests");
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return (null, Unread(json, ex));
        }
    }

    /// <summary>Where a terminal's control sequences begin.</summary>
    private const byte Esc = 0x1b;

    /// <summary>
    /// What stands in <paramref name="rest"/> once its whitespace and its terminal control sequences are passed - those
    /// that begin with <c>ESC [</c> and end in their one final byte, <c>@</c> to <c>~</c> - or null where nothing does.
    /// </summary>
    /// <param name="rest">What a runner wrote after its listing.</param>
    private static string? Beyond(ReadOnlySpan<byte> rest)
    {
        var at = 0;

        while (at < rest.Length)
        {
            if (rest[at] == Esc && at + 1 < rest.Length && rest[at + 1] == (byte)'[')
            {
                at += 2;

                while (at < rest.Length && rest[at] is not (>= (byte)'@' and <= (byte)'~'))
                {
                    at++;
                }

                at++;
            }
            else if (char.IsWhiteSpace((char)rest[at]))
            {
                at++;
            }
            else
            {
                break;
            }
        }

        if (at >= rest.Length)
        {
            return null;
        }

        var standing = Encoding.UTF8.GetString(rest[at..]).Trim();

        return standing[..Math.Min(80, standing.Length)];
    }

    /// <summary>
    /// Why <paramref name="json"/> is none the reader takes, to follow "which": where the JSON reader stopped and what stands
    /// there, so that an answer refused is an answer explained - a runner that says more than its listing is told of the line
    /// it added.
    /// </summary>
    /// <param name="json">What the runner wrote, whole.</param>
    /// <param name="ex">What the reader raised.</param>
    private static string Unread(string json, Exception ex)
    {
        var said = ex.Message.TrimEnd('.');
        var lines = json.Split('\n');

        if (ex is JsonException broken && broken.LineNumber is { } line && line < lines.Length && !string.IsNullOrWhiteSpace(lines[line]))
        {
            var standing = lines[line].Trim();
            var shown = standing[..Math.Min(80, standing.Length)];

            return line == 0
                ? $"is no JSON: it begins '{shown}', where the reader stopped ({said})"
                : $"is no JSON whole: its line {line + 1} begins '{shown}', where the reader stopped ({said})";
        }

        return $"is no JSON the reader takes: {said}";
    }

    /// <summary>
    /// The platform's listing: an object whose <c>tests</c> each have a <c>uid</c> and, where it is known, a <c>type</c>. It
    /// says nothing of which would be skipped.
    /// </summary>
    private static IEnumerable<ApplicationTest>? OfPlatform(JsonPart root)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("tests", out var tests) && tests.ValueKind == JsonValueKind.Array
            ? tests.EnumerateArray().Select(test =>
            {
                var type = test.TryGetProperty("type", out var said) && said.ValueKind == JsonValueKind.Object ? said : default;
                var named = TextOf(type, "typeName");
                var method = TextOf(type, "methodName");
                var uid = TextOf(test, "uid") ?? throw new FormatException("A test has no uid.");
                var shown = TextOf(test, "displayName") ?? string.Empty;

                return new ApplicationTest(
                    uid,
                    named is null || method is null ? null : RunBy(uid, TextOf(type, "namespace") is { Length: > 0 } space ? $"{space}.{named}" : named, method, shown),
                    method,
                    shown);
            })
            : null;

    /// <summary>
    /// The class that runs the test <paramref name="uid"/>, said to be of <paramref name="type"/>, by the name its report
    /// gives it. NUnit says the type that declares the test, and names what runs it in the id alone, the test's fully
    /// qualified name: the class that inherits it (<c>Ns.Built.Kept</c>, of <c>Ns.Base</c>), and the fixture as it is given
    /// arguments or a name (<c>Ns.Given("eu",2).One</c>), which its report names as its class. Where its source names the
    /// test itself (<c>Ns.Built.A case</c>), it is of the type where the id begins with that; else the name it is shown by
    /// begins with the class, without its namespace, and the class is the first of that one's names. An id of another form,
    /// as a digest, says nothing of it.
    /// </summary>
    /// <param name="uid">The test's id.</param>
    /// <param name="type">The type it is said to be of, with its namespace.</param>
    /// <param name="method">Its method.</param>
    /// <param name="shown">The name it is shown by.</param>
    private static string RunBy(string uid, string type, string method, string shown)
    {
        if (uid.StartsWith($"{type}.", StringComparison.Ordinal))
        {
            return type;
        }

        var runs = VstestShards.ClassOf(uid);

        if (runs.Length < uid.Length && uid.AsSpan(runs.Length + 1) is var rest && rest.StartsWith(method, StringComparison.Ordinal) && (rest.Length == method.Length || rest[method.Length] is '(' or '<'))
        {
            return runs;
        }

        var first = shown;

        while (VstestShards.ClassOf(first) is var less && less.Length < first.Length)
        {
            first = less;
        }

        return first.Length < shown.Length && (uid == shown || uid.EndsWith($".{shown}", StringComparison.Ordinal)) ? uid[..^(shown.Length - first.Length)] : type;
    }

    /// <summary>
    /// xUnit's own listing: an array of tests, each with its <c>ID</c>, its <c>Class</c> and its <c>Method</c>; why it would
    /// be skipped, as <c>Skip</c>, where its code says so as it is compiled; and, from 4.0, whether it is <c>Explicit</c>,
    /// which is run only where the runner is told <c>on</c> or <c>only</c>, the last of which runs no other. Its
    /// <c>Assembly</c> and its <c>Traits</c> - each name with a list of its values - are what its filters read beside them.
    /// </summary>
    private static IEnumerable<ApplicationTest>? OfXunit(JsonPart root, string? explicitly)
    {
        var (on, only) = (Told("on"), Told("only"));

        return root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray().Select(test => new ApplicationTest(
                TextOf(test, "ID") ?? throw new FormatException("A test has no ID."),
                TextOf(test, "Method") is null ? null : TextOf(test, "Class"),
                TextOf(test, "Method"),
                TextOf(test, "DisplayName") ?? string.Empty)
            {
                Off = TextOf(test, "Skip") is not null
                    || (test.TryGetProperty("Explicit", out var said) && (said.ValueKind == JsonValueKind.True ? !on && !only : only)),
                Assembly = TextOf(test, "Assembly"),
                Traits = TraitsOf(test),
            })
            : null;

        bool Told(string value) => string.Equals(explicitly, value, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The traits xUnit's listing gives <paramref name="test"/>, each name with its values, in its order; none where it gives none.</summary>
    /// <exception cref="FormatException">A trait's values are not a list of text.</exception>
    private static IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> TraitsOf(JsonPart test)
        => test.TryGetProperty("Traits", out var traits) && traits.ValueKind == JsonValueKind.Object
            ? [.. traits.EnumerateObject().Select(trait => new KeyValuePair<string, IReadOnlyList<string>>(
                trait.Name,
                trait.Value.ValueKind == JsonValueKind.Array && trait.Value.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String)
                    ? [.. trait.Value.EnumerateArray().Select(value => value.GetString()!)]
                    : throw new FormatException($"A test's trait '{trait.Name}' is no list of text.")))]
            : [];

    private static string? TextOf(JsonPart element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static HarnessException Unlisted(string why) => new(HarnessExit.CommandFailed, UnlistedWords(why));

    /// <summary>What a refusal of the listing says, <paramref name="why"/> first: that no test was run.</summary>
    private static string UnlistedWords(string why) => $"{why}. No test was run.";

    /// <summary>Why <paramref name="file"/>, the configuration of <paramref name="application"/>, could not be read, <paramref name="why"/> said after it.</summary>
    private static string ConfigurationUnread(string file, TestApplication application, string why)
        => $"'{file}', the configuration of '{application.Path}', could not be read: {why.TrimEnd('.')}";
}

/// <summary>One application a leg's tests are in.</summary>
/// <param name="Path">The application, as a refusal names it.</param>
/// <param name="Starting">What starts it: its program, and what stands before its own arguments.</param>
/// <param name="Shown">How many tests <c>dotnet test</c> shows of it; <see langword="null"/> where that is not what runs it.</param>
internal sealed record TestApplication(string Path, TestCommand Starting, int? Shown = null);

/// <summary>One test an application listed.</summary>
/// <param name="Id">What the application knows it by, in the build that listed it.</param>
/// <param name="Class">The class it is of, with its namespace; <see langword="null"/> where the application does not say.</param>
/// <param name="Method">Its method; <see langword="null"/> where the application does not say.</param>
/// <param name="Shown">The name it is shown by.</param>
internal sealed record ApplicationTest(string Id, string? Class, string? Method, string Shown)
{
    /// <summary>Its class and method, as its results name it.</summary>
    public string Full => $"{Class}.{Method}";

    /// <summary>As <see cref="ListedTest.Off"/>.</summary>
    public bool Off { get; init; }

    /// <summary>The file of the assembly it is in, where the application says it.</summary>
    public string? Assembly { get; init; }

    /// <summary>Its traits, each name with its values, as the application lists them; none where it says none.</summary>
    public IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Traits { get; init; } = [];
}
