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
