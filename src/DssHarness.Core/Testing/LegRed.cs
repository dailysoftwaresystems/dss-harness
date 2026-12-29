using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;

namespace DssHarness.Core.Testing;

/// <summary>One test a leg's run reported red, by its name.</summary>
/// <param name="Name">
/// The test by its whole name (<c>ReportedTest.Full</c>): its class and its name where its report says both, else the file
/// that holds it and its name where its report says that file, else its name - for a source file whose loading failed, that
/// file.
/// </param>
/// <param name="Unit">
/// The unit of the leg's listing that holds it, where the leg's tests were listed - in shards, or chosen by a work item's
/// changes - and a unit holds it: the one its runner lists it by (<c>ITestShardStrategy.ListedAs</c>); <see langword="null"/>
/// where the leg ran its tests whole, unlisted, or no unit of its listing holds it.
/// </param>
/// <param name="Shard">The shard that ran it, by its number from 1; <see langword="null"/> where its tests ran in one process, or it is the whole command's.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Name"/> must be there, as every writer of one writes it; each other member is left out where it is null, and read so.</remarks>
public sealed record LegRedTest([property: JsonRequired] string Name, string? Unit = null, int? Shard = null)
{
    /// <summary>The class its report names it of, where the report names one: its <see cref="Name"/> begins with it and a dot.</summary>
    public string? Class { get; init; }

    /// <summary>
    /// The source file its report names it in, as its runner names that file from where the leg's tests start
    /// (<c>SourceFiles.Name</c>) - so a copy of the tree elsewhere names it alike; <see langword="null"/> where the report names none.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The project of its runner's that ran it, where its report names one: Playwright's, and a TRX's, the program that holds it.</summary>
    public string? Project { get; init; }

    /// <summary>
    /// The test as its report named it, its time aside: what its runner's strategy reads to say which names its listing
    /// lists it by (<c>ITestShardStrategy.ListedAs</c>), as it did when the run named it red - the one rule a test reported is
    /// found in a listing by, so a run again finds it where any run would.
    /// </summary>
    public Results.ReportedTest Reported()
        => new(Before is { } before && Name.StartsWith(before, StringComparison.Ordinal) ? Name[before.Length..] : Name, Class, null)
        {
            Source = Source,
            Project = Project,
            Red = true,
        };

    /// <summary>What its whole name holds before the name its report gives it: its class, or the file that holds it; null where neither.</summary>
    private string? Before => Class is { } owner ? owner + "." : Source is { } source ? Results.ReportedTest.FilePrefix(Project, source) : null;

    /// <summary>The red test <paramref name="test"/> is, with the unit that holds it and the shard that ran it where they are known.</summary>
    /// <param name="test">The test its report named red, its source named from where the leg's tests start.</param>
    /// <param name="unit">The unit that holds it.</param>
    /// <param name="shard">The shard that ran it.</param>
    public static LegRedTest Of(Results.ReportedTest test, string? unit = null, int? shard = null)
    {
        ArgumentNullException.ThrowIfNull(test);

        return new LegRedTest(test.Full, unit, shard) { Class = test.Class, Source = test.Source, Project = test.Project };
    }

    /// <summary>
    /// The test as a line names it: its name, then the project that ran it where its name does not say it - one of a class,
    /// which several projects may each have - the unit that holds it and the shard that ran it, where it has them.
    /// </summary>
    public string Describe()
    {
        IReadOnlyList<string> of =
        [
            .. Class is not null && Project is { Length: > 0 } project ? [$"project '{project}'"] : Array.Empty<string>(),
            .. Unit is { } unit ? [$"unit '{unit}'"] : Array.Empty<string>(),
            .. Shard is { } shard ? [string.Create(System.Globalization.CultureInfo.InvariantCulture, $"shard {shard}")] : Array.Empty<string>(),
        ];

        return of.Count == 0 ? Name : $"{Name} ({string.Join(", ", of)})";
    }
}

/// <summary>
/// Why a part of a red leg's run that failed, and whose reports name red tests, may have failed beyond them: its runner
/// defines nothing that says its failure is theirs alone, or what it defines says otherwise (<see cref="LegRed.BeyondOfAsync"/>).
/// </summary>
/// <param name="Part">The part, as its line names it - a shard, the whole command its shards are held to; <see langword="null"/> for a leg's one process.</param>
/// <param name="Why">What its runner says of its failure beside those tests, or why it says nothing, as a clause.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocumentRed"/>) - <paramref name="Why"/> must be there, as every writer of one writes it; <paramref name="Part"/> is left out where it is null, and read so.</remarks>
public sealed record LegRedBeyond(string? Part, [property: JsonRequired] string Why)
{
    /// <summary>
    /// Whether how the part ended, or what it reported, shows that more failed than its red tests - an exit code its runner
    /// ends with otherwise, a failure its report names outside its tests - and not only that nothing says otherwise. Written
    /// where it is so alone, and read so.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shown { get; init; }

    /// <summary>What the leg's line says of it.</summary>
    public string Describe() => $"{Part ?? "its run"} may have failed beyond the tests its reports name red: {Why}";
}

/// <summary>
/// Every test a red leg's run reported red, by its name, however many - as the digest keeps every one of them - each with the unit of the leg's listing that holds it and the shard that ran it; and why which tests are
/// red is not known, or not all of it, where it is not. What tells who broke a red test runs these again by name.
/// </summary>
/// <param name="Tests">Each test reported red, in the order the reports named them: a shard's after the shard before it.</param>
/// <param name="Unknown">
/// Why which tests are red is not known, or not all of it, as a clause says it: the leg's tests wrote no report of each test
/// that the harness reads, or a report could not be read whole; <see langword="null"/> where every report was read whole.
/// Where it says something, the leg's red is more than its named tests can stand for.
/// </param>
/// <remarks>A ledger's line is read back as the record it writes (<see cref="Execution.LedgerDocumentRed"/>), never as this.</remarks>
public sealed record LegRed(IReadOnlyList<LegRedTest> Tests, string? Unknown = null)
{
    /// <summary>
    /// What a leg whose tests write no report of each test says: which tests are red is not known, so the leg is the one red
    /// test there is.
    /// </summary>
    public const string NoReport = "its tests write no report of each test that the harness reads, so which of them are red is not known";

    /// <summary>
    /// What a red leg says whose runner was to write a report and left none its results name: where it was looked for, and what stands there. Which tests are red
    /// is not known from a report, so whatever goes by their names - who broke them, a run again of them alone - takes the leg whole.
    /// </summary>
    /// <param name="named">What the leg's results name.</param>
    /// <param name="directory">The run's results directory.</param>
    /// <param name="holds">The files in it, by their paths there; null where there is no directory.</param>
    public static string Unwritten(IReadOnlyList<string> named, string directory, IReadOnlyList<string>? holds)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var stands = holds switch
        {
            null => "no directory is there",
            [] => "nothing is there",
            [var first, ..] => $"none of the {ReportText.Counted(holds.Count, "file")} there is one of them, '{first}' the first",
        };

        return $"its runner wrote no report its results name ({string.Join(", ", named)}) in '{directory}', where {stands}, so which of its tests are red is not known from one: what its runner printed says it alone";
    }

    /// <summary>
    /// What a red read back says of why its run may have failed beyond its named tests where what wrote it does not say it was
    /// told - an earlier release, which never asked: whether its failure is theirs alone is not known.
    /// </summary>
    public const string Unsaid = "what wrote its red, an earlier release, did not say whether its run's failure is those tests' alone";

    /// <summary>What a part says whose runner no one strategy of this build serves: nothing it defines is read.</summary>
    public const string NoStrategy = "no one strategy of this build serves its runner, so nothing it defines is read to say its failure is those tests' alone";

    /// <summary>
    /// The first part of the leg's run that failed, its reports naming red tests, that may have failed beyond them
    /// (<see cref="BeyondOfAsync"/>); <see langword="null"/> where each such part's failure is known to be its red tests' alone. Where
    /// it says something, the leg is never proved red before the work item's changes by its named tests: its run's failure
    /// may be more than they stand for.
    /// </summary>
    public LegRedBeyond? Beyond { get; init; }

    /// <summary>
    /// Whether the leg's red is named: its run named red tests, and which are red is known whole (<see cref="Unknown"/>) -
    /// whatever it says of whether its run failed beyond them (<see cref="Beyond"/>), a doubt and no evidence of a failure
    /// beside them. The one reading of a red as its named tests: a leg whose red is not so is its one red test itself, and is
    /// red in a run again only where that run's red is not so either, for a run whose red is so failed otherwise.
    /// </summary>
    public bool Named => Tests.Count > 0 && Unknown is null;

    /// <summary>
    /// Why a part of a leg's run - one process, a shard, the whole command its shards are held to - says what of its red is
    /// not known, where it failed though the reports it wrote, read whole, name no red test: its failure is none of its
    /// tests' its reports name - a coverage bound missed, a failure its runner gives by its exit alone - so beside red tests
    /// another part named, the leg's red is more than they stand for, and a proof takes the leg whole. <see langword="null"/>
    /// where it did not fail, or a report of it names a red test. The one owner of a failure no report names, read by one
    /// process's reader and by each shard's and the whole command's.
    /// </summary>
    /// <param name="part">The part, as its line names it; <see langword="null"/> for a leg's one process.</param>
    /// <param name="failed">Whether it failed.</param>
    /// <param name="namesRed">Whether a report of it names a red test.</param>
    public static string? Unexplained(string? part, bool failed, bool namesRed)
        => failed && !namesRed ? $"{part ?? "its run"} failed, yet no report of it names a red test, so which of its tests are red, if any, is not known" : null;

    /// <summary>
    /// Why a part of a leg's run - one process, a shard's, the whole command its shards are held to - that failed, and whose
    /// reports name red tests, may have failed beyond them: what the one strategy that serves its runner says of a run of it
    /// that ended as <paramref name="ended"/> says (<see cref="Shards.ITestShardStrategy.BeyondAsync"/>), by what that runner itself
    /// defines; and where none serves it, that nothing is read (<see cref="NoStrategy"/>). <see langword="null"/> where it did
    /// not fail, where its reports name no red test - its failure is none of theirs (<see cref="Unexplained"/>) - and where
    /// what its runner defines says its failure is theirs alone. The one owner of whether a failed part's red is wholly its
    /// named tests', read by one process's reader and by each shard's and the whole command's.
    /// </summary>
    /// <param name="part">The part, as its line names it; <see langword="null"/> for a leg's one process.</param>
    /// <param name="failed">Whether it failed.</param>
    /// <param name="namesRed">Whether a report of it names a red test.</param>
    /// <param name="strategy">The one strategy that serves the leg's runner; <see langword="null"/> where none does.</param>
    /// <param name="ended">How it ended, and what it was started as: asked of only where it failed and names red tests.</param>
    /// <param name="cancellationToken">Cancels what the strategy reads of the run.</param>
    public static async Task<LegRedBeyond?> BeyondOfAsync(
        string? part,
        bool failed,
        bool namesRed,
        Shards.ITestShardStrategy? strategy,
        Func<Shards.RedRunEnded> ended,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (!failed || !namesRed)
        {
            return null;
        }

        if (strategy is null)
        {
            return new LegRedBeyond(part, NoStrategy) { Shown = !FailsWith(null, ended().ExitCode) };
        }

        var how = ended();

        return await strategy.BeyondAsync(how, cancellationToken).ConfigureAwait(false) is { } why
            ? new LegRedBeyond(part, why) { Shown = strategy.ShowsMore(how) }
            : null;
    }

    /// <summary>
    /// Whether <paramref name="code"/> is one the leg's runner ends with where a test failed, as the one strategy that serves it
    /// says (<see cref="Shards.ITestShardStrategy.FailsWith"/>); of a runner none serves, the 1 nearly every one ends with, or
    /// the 101 Rust's does. Any other is a program that ended of something else.
    /// </summary>
    /// <param name="strategy">The strategy; <see langword="null"/> where none serves the runner.</param>
    /// <param name="code">The code; <see langword="null"/> where it ended with none of its own.</param>
    public static bool FailsWith(Shards.ITestShardStrategy? strategy, int? code) => strategy?.FailsWith(code) ?? code is 1 or 101;

    /// <summary>
    /// Why which of a leg's tests are red is not known whole for <paramref name="test"/>, as a clause says it: a red word of
    /// its report's of a failure it names no test by - what a source file set up or tore down threw - that the leg's runner
    /// lists by no name (<c>ITestShardStrategy.ListedAs</c>), as a Mocha hook's is. It is no red test, for nothing can run it
    /// again by its name, and the tests it stood before did not run. <see langword="null"/> for every other test: a red one
    /// is a red test by its name (<see cref="LegRedTest.Of"/>), a source file's own failure its runner lists by that file -
    /// jest's, Dart's loading - among them. The one owner of which of a report's red words a leg keeps as no red test.
    /// </summary>
    /// <param name="test">A test a report named.</param>
    /// <param name="strategy">The one strategy that serves the leg's runner; <see langword="null"/> where none does, and every red word is a red test.</param>
    public static string? Unnamed(Results.ReportedTest test, Shards.ITestShardStrategy? strategy)
    {
        ArgumentNullException.ThrowIfNull(test);

        return test is { Red: true, Loaded: true } && strategy is not null && !strategy.ListedAs(test).Any()
            ? $"its report names a failure by no test its runner can be given, '{test.Full}'{(test.Source is { } source ? $" of '{source}'" : string.Empty)}, so which of its tests are red is not known"
            : null;
    }

    /// <summary>
    /// What the leg's line says of them: how many are red, why which are is not known, or not all of it, where it is not, and
    /// why its run may have failed beyond them where it may.
    /// </summary>
    public string Describe()
    {
        var named = $"{ReportText.Counted(Tests.Count, "test")} reported red";
        var known = Unknown is { } unknown ? $"{named}; {unknown}" : named;

        return Beyond is { } beyond ? $"{known}; {beyond.Describe()}" : known;
    }

    /// <summary>
    /// The red tests of a leg's run from the reports of each part of it - each shard's, and the whole command's where its
    /// shards were held to it - in order; why which are red is not known where a part's reports could not be read whole, and
    /// why a part may have failed beyond the tests it named: the first such reason of each, one that is shown before one that is a doubt.
    /// </summary>
    /// <param name="parts">Each part's red tests, why they are not known whole, and why it may have failed beyond them, in the order the parts ran.</param>
    public static LegRed Of(IEnumerable<(IReadOnlyList<LegRedTest> Red, string? Unread, LegRedBeyond? Beyond)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var tests = new List<LegRedTest>();
        string? unknown = null;
        LegRedBeyond? beyond = null;

        foreach (var (red, unread, more) in parts)
        {
            tests.AddRange(red);
            unknown ??= unread;
            beyond = beyond is null || (more is { Shown: true } && !beyond.Shown) ? more ?? beyond : beyond;
        }

        return new LegRed(tests, unknown) { Beyond = beyond };
    }
}

/// <summary>How a name of a leg's listing - a unit's, or one a test is listed by - came out of its run (<see cref="LegReported.Listed"/>).</summary>
/// <param name="Name">The name, as the listing gives it.</param>
/// <param name="Came">How it came out (<see cref="Affected.AgainOutcomes"/>): passed, red or skipped.</param>
public sealed record LegListedCame([property: JsonRequired] string Name, [property: JsonRequired] string Came);

/// <summary>
/// Of a leg whose tests ran under a filter given their runner as written - no listing says what that filter selects -
/// every test its run's reports named an outcome of, each once by its name: the tests the filter selected that its run
/// reported, read by the one reader of each part's reports as it reads their red (one process's, each shard's); and why
/// they may not be every test the filter selected, where they may not. What a test only that filter may have selected is
/// judged by: selected where it is among them, and not where they are every one. And of a work item's own run of a leg,
/// whatever it chose of its tests - its changes' choice, units given by name, or every test - the same, as its run asks
/// (<see cref="Option"/>): how each test of what it ran came out, by its own outcome, which a unit, or the leg whole, that
/// passed does not say of a test of it its run skipped.
/// </summary>
/// <remarks>
/// <para>
/// A crash of its tests' process ends a part with a code its runner does not end with of its own, which the strategy that
/// serves its runner reads (<see cref="LegRed.BeyondOfAsync"/>), or with reports that name no red test
/// (<see cref="LegRed.Unexplained"/>); a stop by the harness or by the user ends the leg with no verdict and no line, so
/// nothing of its run is kept as what its filter or its choice selected.
/// </para>
/// <para>
/// The one shape of what a run's reports said of each test: a work item's own run keeps it in the run's record of affected
/// tests as its line keeps it (<c>FlowAffectedReported</c>), a run under a filter as a person wrote it and every other
/// alike. Wherever it is read back - a ledger's line, and that record - it is read through its one constructor, which holds
/// each test said skipped among those named, a refusal of one that is not naming where it was read; <see cref="Tests"/>
/// must be there, as every writer of one writes it; <see cref="Unknown"/> is left out where it is null, and
/// <see cref="Skipped"/> where it is empty, and each read so.
/// </para>
/// </remarks>
public sealed record LegReported
{
    /// <summary>
    /// What a run's reports said of each test: <paramref name="tests"/>, those of them <paramref name="skipped"/> says no
    /// report said ran, and why they may not be every one - the one constructor, which a line or a record read back is read
    /// through too, so a test said skipped is always one of the tests named, wherever one is made.
    /// </summary>
    /// <param name="tests">Each test its reports named (<see cref="Tests"/>).</param>
    /// <param name="unknown">Why they may not be every one (<see cref="Unknown"/>); <see langword="null"/> where they are.</param>
    /// <param name="skipped">Those of <paramref name="tests"/> no report said ran (<see cref="Skipped"/>); none where <see langword="null"/>.</param>
    /// <exception cref="JsonException">A test <paramref name="skipped"/> holds is none of <paramref name="tests"/>.</exception>
    [JsonConstructor]
    public LegReported(IReadOnlyList<string> tests, string? unknown = null, IReadOnlyList<string>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var named = tests.ToHashSet(StringComparer.Ordinal);

        if ((skipped ?? []).FirstOrDefault(test => !named.Contains(test)) is { } outside)
        {
            throw new JsonException($"its reports skip '{outside}', which is none of the tests they named");
        }

        Tests = tests;
        Unknown = unknown;
        Skipped = skipped ?? [];
    }

    /// <summary>
    /// Each test its reports named, passed, red or skipped, by its name as a report names it (<c>ReportedTest.Full</c>), each
    /// once, in ordinal order: selected by the filter or the choice, whether it ran or not (<see cref="Skipped"/>).
    /// </summary>
    /// <remarks>
    /// Required wherever it is read back (<see cref="JsonRequiredAttribute"/>), by a reader that takes a member its record
    /// must have from that mark alone - a ledger's (<c>LedgerDocument</c>), whose writer leaves out every member that is
    /// null, so it never takes a constructor's parameter as required - and by one that does alike. The serializer takes the
    /// mark only of a member it can set, so its setter is the reader's alone (<see cref="JsonIncludeAttribute"/>): nothing
    /// else sets it, and a test said skipped stays one of the tests named, as the one constructor holds it.
    /// </remarks>
    [JsonRequired]
    [JsonInclude]
    public IReadOnlyList<string> Tests { get; private init; }

    /// <summary>
    /// Of <see cref="Tests"/>, those every report that named them says did not run - skipped, disabled, or left for a run
    /// that asks for them - each once, in ordinal order, as a run again tells them (<see cref="Affected.AgainOutcomes.Skipped"/>):
    /// selected by the filter or the choice and never passed by its run. Empty where none was; each one of <see cref="Tests"/>, as its one
    /// constructor holds it.
    /// </summary>
    [LeftOutWhereEmpty]
    public IReadOnlyList<string> Skipped { get; }

    /// <summary>
    /// Why they may not be every test the filter or the choice selected, as a clause says it: a bound stopped a part of its run
    /// (<see cref="Stopped"/>), its tests write no report the harness reads (<see cref="NoReport"/>), a report could not be read
    /// whole, a part of its run did not report what it was dealt, failed though its reports name no red test or may have failed
    /// beyond those they name - a crash of its tests' process among them - or came to neither a pass nor a failure;
    /// <see langword="null"/> where they are: every part of its run ended on its own, and its runner wrote its result.
    /// </summary>
    public string? Unknown { get; init; }

    /// <summary>
    /// How each name the leg's listing gives came out, where a work item's own run or a call that measures asked of each test:
    /// every unit it ran and every name a test of it is listed by, as whoever reads the reports holds a test to its listing
    /// (<see cref="Affected.NamesCame"/>) - red where a test of it is, else passed where one ran, else skipped - in
    /// ordinal order, but a name a report gives a test itself, which that test's own outcome says; and each title one source
    /// file alone of a whole run gives. <see langword="null"/>
    /// where it was not told: a run that did not ask, a host of an earlier release, a runner no strategy serves.
    /// </summary>
    /// <remarks>What looks a name up finds it here or among <see cref="Tests"/>, exactly, and never takes one apart.</remarks>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LegListedCame>? Listed { get; init; }

    /// <summary>
    /// Whether its run was given a filter as written, so it ran some tests of the leg, whichever they are, and is never read
    /// as a run of every one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Filtered { get; init; }

    /// <summary>This with its one text, why its tests may not be every one, as <paramref name="show"/> tells it: the one form a line is written in and read back from.</summary>
    /// <param name="show">What a text becomes.</param>
    public LegReported Through(Func<string, string> show)
    {
        ArgumentNullException.ThrowIfNull(show);

        return Unknown is { } why ? this with { Unknown = show(why) } : this;
    }

    /// <summary>This with how each name of the leg's listing came out (<see cref="Listed"/>), by <paramref name="came"/>.</summary>
    /// <param name="came">What the reports said of each name; <see langword="null"/> where it was not told.</param>
    public LegReported With(IReadOnlyDictionary<string, string>? came)
    {
        var named = Tests.ToHashSet(StringComparer.Ordinal);

        return this with { Listed = came is null ? null : [.. came.Where(name => !named.Contains(name.Key)).OrderBy(name => name.Key, StringComparer.Ordinal).Select(name => new LegListedCame(name.Key, name.Value))] };
    }

    /// <summary>What a leg whose tests write no report of each test says: which of them its run ran is not known.</summary>
    public const string NoReport = "its tests write no report of each test that the harness reads, so which of them it ran is not known";

    /// <summary>
    /// The hidden option of <c>test</c> that asks each leg's line to keep every test its reports named, whatever chooses its
    /// tests (<see cref="TestRequest.EachTest"/>): given alone, beside whatever else a host is given, to a host running one leg
    /// of a work item's own test step by the machine that asked, and typed by nobody.
    /// </summary>
    public const string Option = "--each-test";

    /// <summary>
    /// The tests <paramref name="tests"/> names, each once, in ordinal order, those no report said ran kept apart
    /// (<see cref="Skipped"/>), and why they may not be every one the filter or the choice selected. The one owner of how what a run's
    /// reports said of each test - one process's, or each shard's - comes to what its line keeps. Linear in what they named.
    /// </summary>
    /// <param name="tests">
    /// Each test the run's reports named, by its name, in any order, as often as they named it, with whether that report said
    /// it ran - passed or red - rather than that it was skipped.
    /// </param>
    /// <param name="unknown">Why they may not be every one the filter or the choice selected; <see langword="null"/> where they are.</param>
    public static LegReported Of(IEnumerable<KeyValuePair<string, bool>> tests, string? unknown)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var ran = new Dictionary<string, bool>(StringComparer.Ordinal);

        foreach (var (test, played) in tests)
        {
            ran[test] = played || ran.GetValueOrDefault(test);
        }

        var names = ran.Keys.Order(StringComparer.Ordinal).ToList();
        return new LegReported(names, unknown, [.. names.Where(test => !ran[test])]);
    }

    /// <summary>
    /// Why a part of a leg's run may not have reported every test it was to run where it did not end on its own: a bound
    /// stopped a process of it - it hung, or ran past its own wall-clock bound - as that process's own result says it
    /// (<see cref="Execution.PhaseResult.StoppedWhy"/>), whatever its reports name, for what it had still to run was never
    /// reported; <see langword="null"/> where each of <paramref name="phases"/> ended on its own. Read ahead of every other
    /// reason, for how the part ended is the cause of what its reports lack.
    /// </summary>
    /// <param name="phases">Each process of the part, as its phase ended, in the order they ran.</param>
    public static string? Stopped(IEnumerable<Execution.PhaseResult> phases)
    {
        ArgumentNullException.ThrowIfNull(phases);

        return phases.Select(phase => phase.StoppedWhy).FirstOrDefault(why => why is not null) is { } stopped
            ? $"{stopped}, so its reports may not name every test it was to run"
            : null;
    }

    /// <summary>
    /// Why a part of a leg's run that came to <paramref name="verdict"/> may not have reported every test it was to run: it
    /// neither passed nor failed - its success went unwitnessed, its machine did not take it, what it ran in moved;
    /// <see langword="null"/> where it passed or failed, which its reports, read whole, say of every test it ran where it
    /// ended on its own - one a bound stopped, which fails, is said by <see cref="Stopped"/>.
    /// </summary>
    /// <param name="part">The part, as its line names it - a shard; <see langword="null"/> for a leg's one process.</param>
    /// <param name="verdict">What it came to.</param>
    public static string? Unfinished(string? part, Execution.LegVerdict verdict)
        => verdict is Execution.LegVerdict.Passed or Execution.LegVerdict.Failed ? null
            : $"{part ?? "its run"} came to {Execution.Verdicts.Display(verdict)}, so its reports may not name every test it was to run";

    /// <summary>
    /// Why a leg's one process may not have reported every test it was to run, by how many its runner said it collected
    /// (<c>ITestShardStrategy.Collected</c>): its reports name another number of tests; <see langword="null"/> where they name
    /// as many, or its runner says nothing the strategy reads.
    /// </summary>
    /// <param name="reported">How many tests its reports named, each once.</param>
    /// <param name="collected">How many its runner said it collected; <see langword="null"/> where it said nothing read.</param>
    public static string? Uncollected(int reported, int? collected)
        => collected is { } count && count != reported
            ? $"its reports name {ReportText.Counted(reported, "test")}, and its runner said it collected {ReportText.Counted(count, "test")}"
            : null;

    /// <inheritdoc/>
    public bool Equals(LegReported? other)
        => other is not null && string.Equals(Unknown, other.Unknown, StringComparison.Ordinal) && Tests.SequenceEqual(other.Tests, StringComparer.Ordinal) && Skipped.SequenceEqual(other.Skipped, StringComparer.Ordinal)
            && Filtered == other.Filtered
            && (Listed is null ? other.Listed is null : other.Listed is { } listed && Listed.SequenceEqual(listed));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Tests.Count, Skipped.Count, Unknown);
}
