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
    /// <param name="words">What the program reads in place of its args, where they name a file that holds them; null where they do not, or it cannot be read.</param>
    public static bool Takes(SplitTests tests, IOwnOptions strategy, Func<IReadOnlyList<string>?>? words = null)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(strategy);

        return !Ctest.Is(tests.Invocation.Runner)
            && !tests.Invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && (strategy.IsOwn(tests.Invocation.FilterArg ?? string.Empty) || strategy.AreOwn(words is null ? tests.Command.Arguments : words() ?? []))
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

    /// <summary>Whether <paramref name="arguments"/>, all its command gives it, hold what only the framework's programs take: such an option, or one another's may take too with a value only its own do.</summary>
    /// <param name="arguments">The arguments.</param>
    bool AreOwn(IReadOnlyList<string> arguments) => arguments.Any(IsOwn);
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
