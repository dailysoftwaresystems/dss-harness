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
            Env: new Dictionary<string, string>(),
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
            Command = new TestCommand(runner, arguments(results), new Dictionary<string, string>()),
            Results = results,
            Start = directory,
            ApplicationsStart = directory,
            Tree = directory,
            Platform = PlatformNames.Linux,
            Files = new PhysicalFileSystem(FilePermissionsFactory.Create()),
            Variable = _ => null,
            Variables = () => [],
            Ask = answers.AskAsync,
        };
    }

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
