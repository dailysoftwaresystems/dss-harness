using DssHarness.Core.Output;

namespace DssHarness.Core.Testing;

/// <summary>One test a leg's run reported red, by its name.</summary>
/// <param name="Name">
/// The test as its report names it: by its class and its name where the report says both (<c>ReportedTest.Full</c>), else
/// by its name - for a source file whose loading failed, that file.
/// </param>
/// <param name="Unit">
/// The unit of the leg's listing that holds it, where the leg's tests were listed - in shards, or chosen by a work item's
/// changes - and a unit holds it: the one its runner lists it by (<c>ITestShardStrategy.ListedAs</c>); <see langword="null"/>
/// where the leg ran its tests whole, unlisted, or no unit of its listing holds it.
/// </param>
/// <param name="Shard">The shard that ran it, by its number from 1; <see langword="null"/> where its tests ran in one process, or it is the whole command's.</param>
public sealed record LegRedTest(string Name, string? Unit = null, int? Shard = null)
{
    /// <summary>The class its report names it of, where the report names one: its <see cref="Name"/> begins with it and a dot.</summary>
    public string? Class { get; init; }

    /// <summary>
    /// The source file its report names it in, as its runner names that file from where the leg's tests start
    /// (<c>SourceFiles.Name</c>) - so a copy of the tree elsewhere names it alike; <see langword="null"/> where the report names none.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The project of its runner's that ran it, where its report names one, as Playwright's does.</summary>
    public string? Project { get; init; }

    /// <summary>
    /// The test as its report named it, its time aside: what its runner's strategy reads to say which names its listing
    /// lists it by (<c>ITestShardStrategy.ListedAs</c>), as it did when the run named it red - the one rule a test reported is
    /// found in a listing by, so a run again finds it where any run would.
    /// </summary>
    public Results.ReportedTest Reported()
        => new(Class is { } owner && Name.StartsWith(owner + ".", StringComparison.Ordinal) ? Name[(owner.Length + 1)..] : Name, Class, null)
        {
            Source = Source,
            Project = Project,
            Red = true,
        };

    /// <summary>The red test <paramref name="test"/> is, with the unit that holds it and the shard that ran it where they are known.</summary>
    /// <param name="test">The test its report named red, its source named from where the leg's tests start.</param>
    /// <param name="unit">The unit that holds it.</param>
    /// <param name="shard">The shard that ran it.</param>
    public static LegRedTest Of(Results.ReportedTest test, string? unit = null, int? shard = null)
    {
        ArgumentNullException.ThrowIfNull(test);

        return new LegRedTest(test.Full, unit, shard) { Class = test.Class, Source = test.Source, Project = test.Project };
    }

    /// <summary>The test as a line names it: its name, then the unit that holds it and the shard that ran it, where it has them.</summary>
    public string Describe()
        => (Unit, Shard) switch
        {
            ({ } unit, { } shard) => $"{Name} (unit '{unit}', shard {shard})",
            ({ } unit, null) => $"{Name} (unit '{unit}')",
            (null, { } shard) => $"{Name} (shard {shard})",
            _ => Name,
        };
}

/// <summary>
/// Why a part of a red leg's run that failed, and whose reports name red tests, may have failed beyond them: its runner
/// defines nothing that says its failure is theirs alone, or what it defines says otherwise (<see cref="LegRed.BeyondOfAsync"/>).
/// </summary>
/// <param name="Part">The part, as its line names it - a shard, the whole command its shards are held to; <see langword="null"/> for a leg's one process.</param>
/// <param name="Why">What its runner says of its failure beside those tests, or why it says nothing, as a clause.</param>
public sealed record LegRedBeyond(string? Part, string Why)
{
    /// <summary>What the leg's line says of it.</summary>
    public string Describe() => $"{Part ?? "its run"} may have failed beyond the tests its reports name red: {Why}";
}

/// <summary>
/// Every test a red leg's run reported red, by its name, however many - unlike the digest, which keeps the first of them for
/// a model to read - each with the unit of the leg's listing that holds it and the shard that ran it; and why which tests are
/// red is not known, or not all of it, where it is not. What tells who broke a red test runs these again by name.
/// </summary>
/// <param name="Tests">Each test reported red, in the order the reports named them: a shard's after the shard before it.</param>
/// <param name="Unknown">
/// Why which tests are red is not known, or not all of it, as a clause says it: the leg's tests wrote no report of each test
/// that the harness reads, or a report could not be read whole; <see langword="null"/> where every report was read whole.
/// Where it says something, the leg's red is more than its named tests can stand for.
/// </param>
public sealed record LegRed(IReadOnlyList<LegRedTest> Tests, string? Unknown = null)
{
    /// <summary>
    /// What a leg whose tests write no report of each test says: which tests are red is not known, so the leg is the one red
    /// test there is.
    /// </summary>
    public const string NoReport = "its tests write no report of each test that the harness reads, so which of them are red is not known";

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

        return !failed || !namesRed ? null
            : strategy is null ? new LegRedBeyond(part, NoStrategy)
            : await strategy.BeyondAsync(ended(), cancellationToken).ConfigureAwait(false) is { } why ? new LegRedBeyond(part, why)
            : null;
    }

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
    /// why a part may have failed beyond the tests it named: the first such reason of each.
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
            beyond ??= more;
        }

        return new LegRed(tests, unknown) { Beyond = beyond };
    }
}
