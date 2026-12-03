using DssHarness.Core.Build;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a test program that is started itself is known, whatever it is called: by an option only its framework's programs
/// take, in a command no other strategy knows by how it starts. The one owner of that rule, for every framework whose tests
/// are a program of their own (<see cref="IOwnOptions"/>).
/// </summary>
internal static class OwnProgram
{
    /// <summary>
    /// Whether a leg's tests are a program of their own that is given such an option: the invocation's <c>filterArg</c>, or
    /// one of its args. Never a command another strategy knows by how it starts - its runner's program, module or entry,
    /// <c>ctest</c> and <c>dotnet test</c> among them, which may hand such an option on to the programs they start - so no
    /// two strategies ever claim one command because of an option's name. The form an invocation gives itself
    /// (<see cref="ConfiguredShardStrategy"/>) is no way of starting, and is not weighed here.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="strategy">The strategy, which says whether an argument gives an option only its framework's programs take.</param>
    public static bool Takes(SplitTests tests, IOwnOptions strategy)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(strategy);

        return !Ctest.Is(tests.Invocation.Runner)
            && !tests.Invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && Given(tests, strategy.IsOwn)
            && !TestShardStrategies.All.Any(other => other is not (IOwnOptions or ConfiguredShardStrategy) && other.Matches(tests));
    }

    /// <summary>Whether the invocation's <c>filterArg</c>, or one of its command's args, is what <paramref name="option"/> says it is.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="option">Whether an argument is the option looked for.</param>
    public static bool Given(SplitTests tests, Func<string, bool> option)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(option);

        return option(tests.Invocation.FilterArg ?? string.Empty) || tests.Command.Arguments.Any(option);
    }
}

/// <summary>
/// A strategy whose runner's tests are a program of their own, known by the options only its framework's programs take
/// (<see cref="OwnProgram"/>), never by how it is started: a program of tests may be called anything.
/// </summary>
internal interface IOwnOptions
{
    /// <summary>Whether <paramref name="argument"/> gives an option only the framework's programs take.</summary>
    /// <param name="argument">An argument of the command, or its filter option.</param>
    bool IsOwn(string argument);
}

/// <summary>
/// A strategy whose program's own filter is read here: a ctest entry that starts its program with a filter of its own - as
/// <c>gtest_discover_tests</c>, <c>doctest_discover_tests</c> and <c>catch_discover_tests</c> add one for each test - is
/// listed as the program it starts, once for every entry that starts it so, and its filter is read of that listing, so the
/// listings are as many as the programs and not as the entries.
/// </summary>
internal interface IReadsItsFilter : ITestShardStrategy
{
    /// <summary>
    /// The command of <paramref name="tests"/> without what of it chooses among its program's tests, and without its reports
    /// (<see cref="ITestShardStrategy.Unreported"/>), so the entries that start one program alike, each choosing its own
    /// tests and writing its own report, list it once; null where it holds what is not read here.
    /// </summary>
    /// <param name="tests">An entry's tests, as its own command runs them.</param>
    TestCommand? Unfiltered(SplitTests tests);

    /// <summary>
    /// What a command that starts the program <paramref name="listing"/> lists chooses of it, by its units' names, as its
    /// framework matches its filter: made once for the listing, in steps linear in its names. A filter of whole names is
    /// looked up, in steps linear in it; one with a wildcard is matched against every name of the listing, as the program
    /// itself matches it, each pair in the steps its framework's own matching takes - a glob's at most the product of the
    /// two lengths - so entries that each give a wildcard cost what the programs themselves would. Null where that filter
    /// cannot be read here, so the entry is listed by its own command.
    /// </summary>
    /// <param name="program">The program's tests, its command unfiltered (<see cref="Unfiltered"/>).</param>
    /// <param name="listing">What the program listed (<see cref="ProgramAsync"/>).</param>
    Func<SplitTests, IReadOnlySet<string>?> Chooser(SplitTests program, TestListing listing);

    /// <summary>
    /// What the program lists for its entries' filters to be read of: its own listing, unless a filter can choose what that
    /// leaves out, or needs more of it than that holds, to be read.
    /// </summary>
    /// <param name="program">The program's tests, its command unfiltered (<see cref="Unfiltered"/>).</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    Task<TestListing> ProgramAsync(SplitTests program, CancellationToken cancellationToken) => ListAsync(program, cancellationToken);
}

/// <summary>
/// What one name given for a work item chooses of what its runner listed of every such name, read as a strategy reads its
/// runner's own filter (<see cref="IReadsItsFilter.Chooser"/>): the one owner of <see cref="ITestShardStrategy.Named"/>
/// for those that read it.
/// </summary>
internal static class NamedByFilter
{
    /// <summary>
    /// What <paramref name="name"/>, given alone after the invocation's filter option, chooses of <paramref name="listing"/>:
    /// the command with every name taken off and that one given (<see cref="OptionValues"/>), its filter read of the listing
    /// as <paramref name="strategy"/> reads it, the chooser made once for the listing. Not read where the invocation names no
    /// filter option, where what that option gives is not the filter the strategy reads - taking it off leaves another
    /// command than taking the strategy's filter off does - or where the strategy does not read the filter so given.
    /// </summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="tests">The leg's tests, as the names were listed: their command given every name.</param>
    /// <param name="listing">What the runner listed of them.</param>
    /// <param name="name">One of the names, as it was given.</param>
    public static NamedChoice Of(IReadsItsFilter strategy, SplitTests tests, TestListing listing, string name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(name);

        var (none, why) = Unnamed(strategy, tests);

        if (none is null)
        {
            return NamedChoice.Unread(why!);
        }

        var alone = none with { Command = none.Command with { Arguments = [.. none.Command.Arguments, .. OptionValues.Of(tests.Invocation.FilterArg!, name)] } };

        // The name given alone is held to the strategy's filter too: a command given no name says nothing of the option.
        if (NotItsFilter(strategy, none, alone) is { } notIts)
        {
            return NamedChoice.Unread(notIts);
        }

        return Choosing(strategy, none, listing)(alone) is { } chosen
            ? NamedChoice.Of(chosen.Order(StringComparer.Ordinal).SelectMany(unit => ListingIndex.Named(listing, unit)))
            : NamedChoice.Unread($"what '{name}' chooses is not read here as {strategy.Runner} reads it");
    }

    /// <summary>
    /// What every name <paramref name="tests"/> are given, together after the invocation's filter option, chooses of
    /// <paramref name="listing"/> - its program's whole listing (<see cref="IReadsItsFilter.ProgramAsync"/>) - read as
    /// <paramref name="strategy"/> reads that filter: in place of a listing of the names, which a runner that lists every
    /// test whatever its filter (Boost.Test) cannot give. Null where the names are not given as that filter
    /// (<see cref="Unnamed"/>), or what they choose is not read here.
    /// </summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="tests">The leg's tests, their command given every name.</param>
    /// <param name="listing">What the program lists whole.</param>
    public static IReadOnlyList<TestUnit>? Together(IReadsItsFilter strategy, SplitTests tests, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        var (none, _) = Unnamed(strategy, tests);

        return none is not null && Choosing(strategy, none, listing)(tests) is { } chosen
            ? [.. chosen.Order(StringComparer.Ordinal).SelectMany(unit => ListingIndex.Named(listing, unit))]
            : null;
    }

    /// <summary>
    /// <paramref name="tests"/> with every name given after the invocation's filter option taken off, where what that option
    /// gives is the filter <paramref name="strategy"/> reads here - taking it off leaves the command taking the strategy's
    /// own filter off leaves - so what the names choose is read of a listing as that filter is; otherwise why not.
    /// </summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="tests">The leg's tests, their command given every name.</param>
    public static (SplitTests? None, string? Why) Unnamed(IReadsItsFilter strategy, SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(tests);

        if (tests.Invocation.FilterArg is not { Length: > 0 } option)
        {
            return (null, "its invocation names no filter option, so nothing says how a name was given");
        }

        var none = tests with { Command = tests.Command with { Arguments = OptionValues.Without(tests.Command.Arguments, option) } };

        return NotItsFilter(strategy, none, tests) is { } why ? (null, why) : (none, null);
    }

    /// <summary>
    /// Why what <paramref name="given"/> is given after the invocation's filter option is not the filter
    /// <paramref name="strategy"/> reads here: taking the strategy's own filter off it leaves another command than taking it
    /// off <paramref name="none"/>, the command with every name after that option taken off; null where it is that filter.
    /// </summary>
    /// <param name="strategy">The strategy.</param>
    /// <param name="none">The tests, their command given no name.</param>
    /// <param name="given">The tests, their command given one name or every name after the invocation's filter option.</param>
    private static string? NotItsFilter(IReadsItsFilter strategy, SplitTests none, SplitTests given)
        => strategy.Unfiltered(none) is { } unfiltered
            && strategy.Unfiltered(given) is { } read
            && unfiltered.Arguments.SequenceEqual(read.Arguments, StringComparer.Ordinal)
            ? null
            : $"its names are given after '{given.Invocation.FilterArg}', which is not the filter {strategy.Runner} is read here by";

    /// <summary>What <paramref name="strategy"/>'s filter chooses of <paramref name="listing"/>, the chooser made once for the listing.</summary>
    private static Func<SplitTests, IReadOnlySet<string>?> Choosing(IReadsItsFilter strategy, SplitTests none, TestListing listing)
        => ListingIndex.Own(listing, $"{nameof(NamedByFilter)} {strategy.Runner}", made => strategy.Chooser(none, made));
}
