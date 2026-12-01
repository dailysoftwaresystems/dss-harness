using DssHarness.Core.Build;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a test program that is started itself is known, whatever it is called: by an option only its framework's programs
/// take. The one owner of that rule, for every framework whose tests are a program of their own.
/// </summary>
internal static class OwnProgram
{
    /// <summary>
    /// Whether a leg's tests are a program of their own that is given such an option: the invocation's <c>filterArg</c>, or
    /// one of its args. Never <c>ctest</c>, nor <c>dotnet test</c>, which may hand one on to the programs they start.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="option">Whether an argument gives an option only the framework's programs take.</param>
    public static bool Takes(SplitTests tests, Func<string, bool> option)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(option);

        return !Ctest.Is(tests.Invocation.Runner)
            && !tests.Invocation.RunsTestsOf(DotnetAdapter.ProgramName)
            && (option(tests.Invocation.FilterArg ?? string.Empty) || tests.Command.Arguments.Any(option));
    }
}
