using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How the tests of an invocation that says itself how they are split are listed, given and reported.</summary>
public sealed class ConfiguredShardStrategyTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ConfiguredShardStrategy _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each line of its list that is not blank is one test, by its own name, or the unit it can be run in and its name. It
    /// is asked by the whole command and the list's arguments after it, with nothing of what a run is given.
    /// </summary>
    [Fact]
    public async Task Each_line_of_its_list_is_a_test_or_its_unit_and_the_test()
    {
        var answers = Printing(" adds, twice\r\n\n  \t \nunits.py\tfirst\nsecond\nunits.py\tthird\tof it\nsecond\n");
        var listing = await _strategy.ListAsync(Tests(answers), TestContext.Current.CancellationToken);

        Assert.Equal(
            [" adds, twice: [ adds, twice]", "units.py: [first][third\tof it]", "second: [second][second]"],
            listing.Units.Select(unit => $"{unit.Name}: {string.Concat(unit.Tests.Select(test => $"[{test.Name}]"))}"));
        Assert.Equal("what its shard form's list prints for a test must be the name its report gives it", listing.MayBeGone);

        var asked = Assert.Single(answers.Asked);

        Assert.Equal(("mytool", "--all --list {name}"), (asked.Program, string.Join(' ', asked.Arguments)));
        Assert.Equal([("OWN", "the leg's")], asked.Environment.Select(variable => (variable.Key, variable.Value)));
    }

    /// <summary>A list of no test is one: that its command chooses none is for whoever deals them to say.</summary>
    [Fact]
    public async Task A_list_may_name_no_test()
    {
        var listing = await _strategy.ListAsync(Tests(Printing(string.Empty)), TestContext.Current.CancellationToken);

        Assert.Empty(listing.Units);
    }

    /// <summary>
    /// What is no whole list is refused and said, so that none of it is ever read as all of it: one its runner failed over,
    /// a line that names half of what it must, and a test in two units, of which a report would not say whose it ran.
    /// </summary>
    [Theory]
    [InlineData(2, "adds\n", "could not list its tests by its shard form's list: it exited 2: adds")]
    [InlineData(0, "units.py\t \n", "printed 'units.py\\t ' for its shard form's list, where a line is a test's name, or its unit's, a tab and the test's")]
    [InlineData(0, "\tfirst\n", "printed '\\tfirst' for its shard form's list, where a line is a test's name, or its unit's, a tab and the test's")]
    [InlineData(0, "a.py\tfirst\nb.py\tfirst\n", "names the test 'first' in two units, 'a.py' and 'b.py', by its shard form's list, and its report would not say whose it ran: have the list, and the report, name each apart")]
    public async Task What_is_no_whole_list_is_refused(int exit, string output, string why)
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests(new Answers((_, _) => new ShardAnswer(exit, output, string.Empty))), TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"'mytool' {why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A shard is one process, given its units in a file, one to a line: its report's arguments follow its command's, then
    /// those that choose its units, and each variable of the form is set over the leg's.
    /// </summary>
    [Fact]
    public void A_shard_is_given_its_units_in_a_file()
    {
        var tests = Tests(Printing(string.Empty));
        var next = Shards.Next(tests);
        IReadOnlyList<TestUnit> units = [new("units.py", [new("first", "first"), new("third", "third")]), new(" adds, twice", [new(" adds, twice", " adds, twice")])];
        var run = Assert.Single(_strategy.Give(tests, new TestListing(units), units, () => next() with { Shard = 2, Shards = 3 }));

        Assert.Equal("units.py\n adds, twice\n", File.ReadAllText(run.Given));
        Assert.Equal(["--all", $"--report={run.Results}", $"--only={run.Given}", "2 of 3", "{none}"], run.Command.Arguments);
        Assert.Equal(
            [("CHOSEN", $"2:{run.Given}"), ("OWN", "the form's"), ("PART", "2/3"), ("REPORT", $"{run.Results}/r.xml")],
            run.Command.Environment.OrderBy(variable => variable.Key, StringComparer.Ordinal).Select(variable => (variable.Key, variable.Value)));
    }

    /// <summary>
    /// The whole command is given what has its runner report, and nothing that chooses: neither the arguments a shard's
    /// units are given by, nor a variable that names them.
    /// </summary>
    [Fact]
    public void The_whole_command_is_given_its_report_and_no_choice_of_units()
    {
        var tests = Tests(Printing(string.Empty));
        var run = _strategy.Whole(tests, Shards.Next(tests)());

        Assert.NotNull(run);
        Assert.Equal(["--all", $"--report={run.Results}"], run.Command.Arguments);
        Assert.Equal(
            [("OWN", "the form's"), ("PART", "1/1"), ("REPORT", $"{run.Results}/r.xml")],
            run.Command.Environment.OrderBy(variable => variable.Key, StringComparer.Ordinal).Select(variable => (variable.Key, variable.Value)));
    }

    /// <summary>A test is listed by its class and its name, where its report has a class, and by nothing else.</summary>
    [Fact]
    public void A_test_is_listed_by_its_whole_name()
    {
        Assert.Equal(["Math.adds"], _strategy.ListedAs(new ReportedTest("adds", "Math", null)));
        Assert.Equal(["adds"], _strategy.ListedAs(new ReportedTest("adds", null, null)));
    }

    private static Answers Printing(string output) => new((_, _) => new ShardAnswer(0, output, "a warning\n"));

    private SplitTests Tests(Answers answers)
    {
        var tests = Shards.Tests(_temp.Path, "mytool", _ => ["--all"], answers);

        return tests with
        {
            Command = tests.Command with { Environment = new Dictionary<string, string> { ["OWN"] = "the leg's" } },
            Invocation = tests.Invocation with
            {
                Shard = new ShardForm
                {
                    List = ["--list", "{{name}}"],
                    Run = ["--only={units}", "{shard} of {shards}", "{{none}}"],
                    Report = ["--report={resultsDir}"],
                    Env = new Dictionary<string, string>
                    {
                        ["OWN"] = "the form's",
                        ["CHOSEN"] = "{shard}:{units}",
                        ["PART"] = "{shard}/{shards}",
                        ["REPORT"] = "{resultsDir}/r.xml",
                    },
                },
            },
        };
    }
}
