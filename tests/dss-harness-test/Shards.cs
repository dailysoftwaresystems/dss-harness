using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Answers what a strategy asks of its runner, as a capture or a test says.</summary>
/// <param name="answer">The answer to each command, given how many came before it.</param>
internal sealed class Answers(Func<TestCommand, int, ShardAnswer> answer)
{
    private readonly List<TestCommand> _asked = [];

    /// <summary>Every command asked, in order.</summary>
    public IReadOnlyList<TestCommand> Asked => _asked;

    /// <summary>Answers one command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Unused: every answer is ready.</param>
    public Task<ShardAnswer> AskAsync(TestCommand command, CancellationToken cancellationToken) => Task.FromResult(Answer(command));

    /// <summary>The answer to one command, for answers that stand in for some of these.</summary>
    /// <param name="command">The command.</param>
    public ShardAnswer Answer(TestCommand command)
    {
        _asked.Add(command);
        return answer(command, _asked.Count - 1);
    }
}

/// <summary>Makes what a shard strategy is given, as the test service does.</summary>
internal static class Shards
{
    /// <summary>An invocation of <paramref name="runner"/>, saying only what a test needs.</summary>
    /// <param name="runner">The runner.</param>
    /// <param name="args">Its arguments.</param>
    /// <param name="filterArg">Its filter option.</param>
    public static ResolvedTestInvocation Invocation(string runner, IReadOnlyList<string>? args = null, string? filterArg = null)
        => new(
            runner,
            args ?? [],
            filterArg,
            ExcludeArg: null,
            ExcludeJoin: null,
            LabelArg: null,
            Cores: null,
            CoresArgs: [],
            CoresEnv: [],
            Env: new EnvironmentVariables(),
            SuccessPattern: "passed",
            CountPattern: null);

    /// <summary>A leg's tests as a strategy is given them.</summary>
    /// <param name="directory">A directory of the test's own, which the leg's records go under.</param>
    /// <param name="runner">The runner.</param>
    /// <param name="arguments">Its arguments, given the results directory they are for.</param>
    /// <param name="answers">What the runner answers.</param>
    /// <param name="filterArg">Its filter option.</param>
    public static SplitTests Tests(string directory, string runner, Func<string, IReadOnlyList<string>> arguments, Answers answers, string? filterArg = null)
    {
        var results = Path.Combine(directory, "results", "listing");

        Directory.CreateDirectory(results);

        return new SplitTests
        {
            Invocation = Invocation(runner, arguments(results), filterArg),
            Command = new TestCommand(runner, arguments(results), new EnvironmentVariables()),
            Results = results,
            Start = directory,
            ApplicationsStart = directory,
            Tree = directory,
            Platform = PlatformNames.Linux,
            Files = new PhysicalFileSystem(FilePermissionsFactory.Create()),
            Variable = _ => null,
            Variables = () => [],
            Ask = answers.AskAsync,
            Listed = _ => Task.FromResult(Listing(directory)),
        };
    }

    /// <summary>
    /// The files below <paramref name="directory"/>, by their paths from it with <c>/</c> between, as a tree's own listing names
    /// them: every one, as no ignore rule leaves any out.
    /// </summary>
    /// <param name="directory">The tree.</param>
    public static IReadOnlyList<DssHarness.Core.Git.GitName> Listing(string directory)
        =>
        [
            .. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(file => new DssHarness.Core.Git.GitName(Path.GetRelativePath(directory, file).Replace(Path.DirectorySeparatorChar, '/'), IsUtf8: true))
                .OrderBy(name => name.Text, StringComparer.Ordinal),
        ];

    /// <summary>
    /// What a pytest run prints that failed by one of the two tests it collected, its header naming no plugin it ran with,
    /// its root directory as <c>{root}</c> (<see cref="RootedIn"/>), and ending with its summary.
    /// </summary>
    public const string PytestRan = PytestHeader + "collected 2 items\n\n" + PytestTests;

    /// <summary>What a pytest run prints as <see cref="PytestRan"/> does, saying it collected three tests.</summary>
    public const string PytestRanOfThree = PytestHeader + "collected 3 items\n\n" + PytestTests;

    /// <summary>What a pytest run prints that passed both of the two tests it collected, as <see cref="PytestRan"/> is printed.</summary>
    public const string PytestPassed = PytestHeader + "collected 2 items\n\n" + PytestPassing;

    /// <summary>What a pytest run prints as <see cref="PytestPassed"/> does, saying it collected three tests.</summary>
    public const string PytestPassedOfThree = PytestHeader + "collected 3 items\n\n" + PytestPassing;

    /// <summary>The header of a pytest run's output, its root directory as <c>{root}</c>.</summary>
    private const string PytestHeader =
        "============================= test session starts ==============================\n"
        + "platform linux -- Python 3.14.3, pytest-9.2.0, pluggy-1.6.0\nrootdir: {root}\n";

    /// <summary>How a pytest run's tests came out, as it prints them: one failed, one passed, and its summary last.</summary>
    private const string PytestTests =
        "tests/test_cart.py .F                                                    [100%]\n\n"
        + "========================= 1 failed, 1 passed in 0.05s ==========================\n";

    /// <summary>How a pytest run's tests came out, as it prints them: both passed, and its summary last.</summary>
    private const string PytestPassing =
        "tests/test_cart.py ..                                                    [100%]\n\n"
        + "============================== 2 passed in 0.05s ===============================\n";

    /// <summary>What <paramref name="output"/> prints with its root directory, <c>{root}</c> in it, as <paramref name="root"/>.</summary>
    /// <param name="output">What a pytest run prints (<see cref="PytestRan"/>).</param>
    /// <param name="root">Its root directory, whole.</param>
    public static string RootedIn(string output, string root) => output.Replace("{root}", root, StringComparison.Ordinal);

    /// <summary>
    /// How a run that failed, its reports naming red tests, ended, as its strategy is asked of it: with
    /// <paramref name="exitCode"/>, having printed <paramref name="output"/>, of it <paramref name="errors"/> to stderr, kept
    /// apart as the harness keeps a test's, started as <paramref name="tests"/>' command - a leg's that reads nothing of its
    /// own where none is given.
    /// </summary>
    /// <param name="exitCode">What it ended with; none where it ended otherwise.</param>
    /// <param name="output">What it printed, both streams.</param>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="errors">What of it went to stderr.</param>
    public static RedRunEnded Ended(int? exitCode, string output = "", SplitTests? tests = null, string errors = "")
    {
        tests ??= new SplitTests
        {
            Invocation = Invocation("runner"),
            Command = new TestCommand("runner", [], new EnvironmentVariables()),
            Results = "results",
            Start = "start",
            ApplicationsStart = "start",
            Tree = "tree",
            Platform = PlatformNames.Linux,
            Files = new PhysicalFileSystem(FilePermissionsFactory.Create()),
            Variable = _ => null,
            Variables = () => [],
        };

        return new RedRunEnded(exitCode, Core.Execution.PhaseOutput.Of(output, errors), tests.Command, tests);
    }

    /// <summary>
    /// <paramref name="ended"/>, its one report <paramref name="report"/>, below <paramref name="records"/>, which stands for the leg's records: a run's report is always
    /// read from there down.
    /// </summary>
    /// <param name="ended">How the run ended.</param>
    /// <param name="records">A directory above the report.</param>
    /// <param name="report">The report, whole.</param>
    /// <param name="reported">Whether each test it was dealt reported an outcome; none where it is not known.</param>
    public static RedRunEnded Reporting(this RedRunEnded ended, string records, string report, bool? reported = true)
        => ended with { Reported = reported, Report = report, Tests = ended.Tests with { Root = records } };

    /// <summary>Makes each run of a shard, its command given the run's own results directory in place of the listing's.</summary>
    /// <param name="tests">The leg's tests.</param>
    public static Func<ShardRun> Next(SplitTests tests)
    {
        var made = 0;

        return () =>
        {
            made++;

            var results = Path.Combine(Path.GetDirectoryName(tests.Results)!, $"s1of2.{made}");

            Directory.CreateDirectory(results);

            return new ShardRun(
                tests.Command with { Arguments = [.. tests.Command.Arguments.Select(argument => argument.Replace(tests.Results, results, StringComparison.Ordinal))] },
                results);
        };
    }
}
