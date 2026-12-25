using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which strategy serves a leg's tests, of every one this build has: told from how they are started, and one alone.</summary>
public sealed class ShardStrategiesTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A strategy says a failed run's failure is its red tests' alone only by what its runner itself defines - pytest's exit
    /// code 1 and Microsoft.Testing.Platform's 2, alone of this build's, each where what its run read says nothing else; every
    /// other leaves it untold whatever its run ended with, naming why: its own reason, or that its runner defines nothing that
    /// tells it.
    /// </summary>
    [Fact]
    public async Task AFailureIsItsRedTestsAlone_OnlyWhereItsRunnersOwnStrategySaysSo()
    {
        Assert.Equal(["dotnet test on Microsoft.Testing.Platform", "pytest"], TestShardStrategies.All.Where(strategy => strategy.Tells is not null).Select(strategy => strategy.Runner));

        foreach (var strategy in TestShardStrategies.All.Where(strategy => strategy.Tells is null))
        {
            foreach (var code in new int?[] { null, 0, 1, 2, 3, 8, 13, 14 })
            {
                Assert.Equal(
                    strategy.Untold ?? $"{strategy.Runner} defines nothing that tells a run that failed by its red tests alone from one that failed beside them too",
                    await strategy.BeyondAsync(Shards.Ended(code), TestContext.Current.CancellationToken));
            }
        }

        Assert.Equal(
            "Catch2 defines nothing that tells a run that failed by its red tests alone from one that failed beside them too",
            await TestShardStrategies.All.Single(strategy => strategy.Runner == "Catch2").BeyondAsync(Shards.Ended(2), TestContext.Current.CancellationToken));
        Assert.Equal(
            "its runner is known only by the invocation's own shard form, which says nothing of what that runner ends with or reports beside its tests",
            await ((ITestShardStrategy)new ConfiguredShardStrategy()).BeyondAsync(Shards.Ended(1), TestContext.Current.CancellationToken));
    }

    /// <summary>Each usual way of starting a runner is served by that runner's strategy and by no other; what may start another is served by none.</summary>
    [Theory]
    [InlineData("ctest|--test-dir|build", null, "ctest")]
    [InlineData("dotnet|test|x.sln", "--filter", "dotnet test on VSTest")]
    [InlineData("./tests/unit", "--filter-class", "xUnit v3's own executable")]
    [InlineData("./build/unit", "--gtest_filter=", "GoogleTest")]
    [InlineData("./build/unit|--reporter|junit::out=r.xml", null, "Catch2")]
    [InlineData("node|node_modules/jest/bin/jest.js|--ci", "-t", "jest")]
    [InlineData("npx|jest", "-t", "jest")]
    [InlineData("npm.cmd|test|--|--ci", "-t", "jest")]
    [InlineData("pnpm|exec|vitest|run", "-t", "vitest")]
    [InlineData("pnpm|t", "-t", "jest")]
    [InlineData("pnpm|tst", "-t", "jest")]
    [InlineData("pnpm|run-script|test", "-t", "jest")]
    [InlineData("yarn|vitest|run", "-t", "vitest")]
    [InlineData("npm|run|unit", "-t", "vitest")]
    [InlineData("npx|playwright|test", "-g", "Playwright")]
    [InlineData("dart|test|--file-reporter|json:r.jsonl", "--name", "dart test")]
    [InlineData("dart|run|test", "--name", "dart test")]
    [InlineData("fvm|dart|test", "--name", "dart test")]
    [InlineData("flutter|test", "--name", "flutter test")]
    [InlineData("fvm|flutter|test", "--name", "flutter test")]
    [InlineData("php|vendor/bin/phpunit", "--filter", "PHPUnit")]
    [InlineData("composer|check", "--filter", "PHPUnit")]
    [InlineData("composer|test", "--filter", null)]
    [InlineData("./build/units|--test-case=in*", "--test-case", "doctest")]
    [InlineData("units|--dt-list-test-cases", "--test-case", "doctest")]
    [InlineData("./build/units|--run_test=shop/*", "--run_test", "Boost.Test")]
    [InlineData("pytest|--test-case=in*|--gtest_filter=a.*|--log_level=all|--rng-seed=3", null, "pytest")]
    [InlineData("python|-m|unittest|--test-case=in*", null, "unittest")]
    [InlineData("units|--no-colors|--order-by=name|--random|--logger=HRF", null, null)]
    [InlineData("mocha|--recursive", "--grep", "mocha")]
    [InlineData("node|node_modules/mocha/bin/mocha.js|--recursive", "--grep", "mocha")]
    [InlineData("jasmine|--no-color", "--filter", "jasmine")]
    [InlineData("node|--test", "--test-name-pattern", "node --test")]
    [InlineData("node|--no-warnings|--test|test/a.test.mjs", "--test-name-pattern", "node --test")]
    [InlineData("cypress|run|--browser|electron", "--spec", "Cypress")]
    [InlineData("npx|cypress|run", "--spec", "Cypress")]
    [InlineData("php|vendor/bin/pest", "--filter", "Pest")]
    [InlineData("pest|--compact", "--filter", "Pest")]
    [InlineData("php|vendor/bin/pest.bat", "--filter", "Pest")]
    [InlineData("pytest|-q|tests", "-k", "pytest")]
    [InlineData("python|-B|-m|pytest|tests", "-k", "pytest")]
    [InlineData("python|-m|unittest|-k|deep|tests", "-k", "unittest")]
    [InlineData("python3|-B|-m|unittest", "-k", "unittest")]
    [InlineData("npm|run|build", null, null)]
    [InlineData("npm|run|unit|--ci", null, null)]
    [InlineData("./build/unit|--reporter|junit", "--test", null)]
    [InlineData("dart|run|build_runner|test", null, null)]
    [InlineData("npx|playwright|show-report", null, null)]
    [InlineData("node|app.js", null, null)]
    [InlineData("node|--test-only|x", null, null)]
    [InlineData("cypress|open", "--spec", "Cypress")]
    [InlineData("php|vendor/bin/phpunit.bat|--filter", "--filter", "PHPUnit")]
    [InlineData("php|app/tests", null, null)]
    [InlineData("python|-m|unittest|app", "-k", "unittest")]
    [InlineData("py|-m|unittest", null, "unittest")]
    [InlineData("py|-V:PythonCore/3.12|-m|pytest|tests", "-k", "pytest")]
    [InlineData("pyw|-m|unittest", null, null)]
    public void Each_way_of_starting_a_runner_is_served_by_its_strategy_alone(string command, string? filter, string? runner)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "test": "jest", "unit": "vitest run", "build": "tsc && vitest run" } }""");
        _temp.WriteFile("composer.json", """{ "scripts": { "check": "phpunit --testsuite unit", "test": ["@check", "phpstan"] } }""");

        var tests = Tests(command, filter);

        Assert.Equal(runner is null ? [] : [runner], TestShardStrategies.All.Where(strategy => strategy.Matches(tests)).Select(strategy => strategy.Runner));
    }

    /// <summary>
    /// A program given options that each say it is another framework's is refused with both named, and with how a way to
    /// split its tests is built: nothing says which lists them.
    /// </summary>
    [Fact]
    public void Tests_two_strategies_would_serve_are_refused()
    {
        var refused = Assert.Throws<HarnessException>(
            () => ShardedTests.StrategyFor(TestShardStrategies.All, "debug", Tests("./unit|--gtest_shuffle|--rng-seed=1", null), new ShardSplit(4)));

        Assert.Equal(
            (HarnessExit.UsageError,
                "Leg 'debug' runs its tests with './unit', and what it is given says that it is each of Catch2, GoogleTest, so nothing was run. "
                + "To build a way, declare the workflow 'shard-tests' in config.json's workflows and have 'dssharness init' write its files, unless both are done, "
                + "then run 'dssharness run-orchestrator shard-tests --input leg=debug --input shards=4'. Or run its tests without --shards."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// An invocation that says itself how its tests are split is split so, whatever its runner is: one no strategy knows,
    /// one a strategy would serve, or one that two would.
    /// </summary>
    [Theory]
    [InlineData("pytest")]
    [InlineData("ctest|--test-dir|build")]
    [InlineData("./unit|--gtest_shuffle|--rng-seed=1")]
    public void An_invocations_own_form_is_chosen_before_any_runner(string command)
    {
        var tests = Tests(command, null);

        tests = tests with { Invocation = tests.Invocation with { Shard = new ShardForm() } };

        Assert.IsType<ConfiguredShardStrategy>(ShardedTests.StrategyFor(TestShardStrategies.All, "debug", tests, new ShardSplit(4, Proves: true)));
    }

    /// <summary>Shards this build lists itself are held to no whole command: its own tests hold them to what their runner runs.</summary>
    [Fact]
    public void Shards_of_a_runner_the_build_knows_are_held_to_no_whole_command()
    {
        var refused = Assert.Throws<HarnessException>(
            () => ShardedTests.StrategyFor(TestShardStrategies.All, "debug", Tests("ctest", null), new ShardSplit(4, Proves: true)));

        Assert.Equal(
            (HarnessExit.UsageError,
                "Leg 'debug' runs its tests with ctest, whose shards this build's own tests hold to what it runs, so nothing was run: "
                + "--prove-shards is for an invocation that has a shard form of its own."),
            (refused.ExitCode, refused.Message));
    }

    private SplitTests Tests(string command, string? filter)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")), filter);
    }
}
