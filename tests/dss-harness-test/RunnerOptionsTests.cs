using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How a runner's command line is told apart into its options and what it is told to test.</summary>
public sealed class RunnerOptionsTests
{
    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("--config -c --name"),
        Flags = RunnerOptions.Set("--quiet -q -b"),
        Lists = RunnerOptions.Set("--project"),
        Place = TargetPlace.Unsaid,
    };

    /// <summary>
    /// An option takes its value from its own argument or the next, a list every one up to the next option, a flag none;
    /// what is left over is what is told to be tested, in order, and so is everything after a lone <c>--</c>.
    /// </summary>
    [Fact]
    public void What_options_take_is_told_from_what_is_tested()
    {
        var words = Options.Read(["one", "--config", "a.json", "--quiet", "two", "--name=x=y", "--project", "p", "q", "-q", "three", "--", "--four", "--"]);

        Assert.Equal(["one", "two", "three", "--four", "--"], words.Targets);
        Assert.Equal(
            [("--config", "--config a.json", "a.json"), ("--quiet", "--quiet", ""), ("--name", "--name=x=y", "x=y"), ("--project", "--project p q", "p q"), ("-q", "-q", "")],
            words.Options.Select(option => (option.Name, string.Join(' ', option.Arguments), string.Join(' ', option.Values))));
        Assert.True(words.Ended);
        Assert.Null(words.Unclear);
        Assert.Null(words.UnclearProblem);
    }

    /// <summary>Every value of an option is told, by each name of it and in order, and whether it is given at all.</summary>
    [Fact]
    public void An_options_values_are_told_by_every_name_of_it()
    {
        var words = Options.Read(["-c", "a", "--config=b", "--quiet", "-cc", "--project"]);

        Assert.Equal(["a", "b", "c"], words.Values("--config", "-c"));
        Assert.Equal(["b"], words.Values("--config"));
        Assert.True(words.Gives("--quiet"));
        Assert.True(words.Gives("--name", "--project"));
        Assert.False(words.Gives("--name"));
    }

    /// <summary>
    /// An option no set names is read by itself where nothing that may be its value follows it: at the end, before another
    /// option, with its value joined, or where it says no to another. Followed by what may be one, it cannot be read, and
    /// the first such is said with what follows it. <c>true</c> or <c>false</c> may be the value of any that takes none.
    /// </summary>
    [Theory]
    [InlineData(null, "x", "--new")]
    [InlineData(null, "--new", "--quiet", "x")]
    [InlineData(null, "--new=x", "y")]
    [InlineData(null, "--no-new", "x")]
    [InlineData(null, "--new", "--", "x")]
    [InlineData("'--new x'", "--quiet", "--new", "x", "--newer", "y")]
    [InlineData("'-z x'", "-z", "x")]
    [InlineData("'--quiet false'", "--quiet", "false", "x")]
    [InlineData("'-qb true'", "-qb", "true")]
    [InlineData("'--no-new false'", "--no-new", "false")]
    [InlineData(null, "--quiet=false", "x")]
    [InlineData(null, "-cfile", "true")]
    [InlineData(null, "--config", "true", "false")]
    [InlineData(null, "true", "--quiet", "falsehood")]
    public void An_unknown_option_before_what_may_be_its_value_cannot_be_read(string? unclear, params string[] arguments)
    {
        var words = Options.Read(arguments);

        Assert.Equal(unclear, words.Unclear);
        Assert.Equal(
            unclear is null
                ? null
                : $"its args give {unclear}, and nothing says whether that is an option and its value or a test beside it: join the two with '=', or give the test first",
            words.UnclearProblem);
    }

    /// <summary>
    /// One dash and several letters are an option and its value, or options that take none, all in one argument - a value
    /// that holds what joins one, where what stands before it is no option of its own; any other is one option no one knows.
    /// </summary>
    [Fact]
    public void Letters_after_one_dash_are_a_value_or_options_of_their_own()
    {
        var words = Options.Read(["-cfile", "-cname=v", "-qb", "-qc", "x"]);

        Assert.Equal(
            [("-c", "-cfile", "file"), ("-c", "-cname=v", "name=v"), ("-q", "-qb", ""), ("-b", "", ""), ("-qc", "-qc", "")],
            words.Options.Select(option => (option.Name, string.Join(' ', option.Arguments), string.Join(' ', option.Values))));
        Assert.Equal("'-qc x'", words.Unclear);
    }

    /// <summary>An option takes an argument that looks like one only where its runner has it do so, and otherwise has no value.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void An_option_takes_another_as_its_value_only_where_its_runner_does(bool takes, int values)
    {
        var words = (Options with { TakesOptions = takes }).Read(["--config", "--quiet"]);

        Assert.Equal((values, !takes), (words.Values("--config").Count, words.Gives("--quiet")));
    }

    /// <summary>What joins an option to its value is the runner's own, the first that stands in its argument.</summary>
    [Fact]
    public void An_option_is_joined_to_its_value_by_what_its_runner_takes()
    {
        var words = (Options with { Joins = "=:" }).Read(["--config:a=b", "--name=C:x", "-c:d", "t:u"]);

        Assert.Equal(["a=b", "d"], words.Values("--config", "-c"));
        Assert.Equal(["C:x"], words.Values("--name"));
        Assert.Equal(["t:u"], words.Targets);
    }

    /// <summary>
    /// What is added stands after the command's own options and before what it is told to test, or what is given in its
    /// place; what is left out goes with its values; and only its own keep the <c>--</c> before them.
    /// </summary>
    [Fact]
    public void What_is_added_stands_between_the_options_and_what_is_tested()
    {
        var words = Options.Read(["one", "--config", "a", "-qb", "--name=n", "--", "-two"]);

        Assert.Equal(["--config", "a", "-qb", "--name=n", "--add=1", "--", "one", "-two"], words.With(["--add=1"]));
        Assert.Equal(["-qb", "--add=1", "three"], words.With(["--add=1"], [Options.Placed("three")], "--config", "--name"));
        Assert.Equal(["--config", "a", "-qb", "--name=n", "--add=1"], words.With(["--add=1"], []));
    }

    /// <summary>
    /// What is given in place of a command's own targets stands where its runner reads each as that name: a path that begins
    /// as an option or a file of arguments does from <c>./</c>, which names the same file (RunnerOptions.Placed, asked once as
    /// a line is measured, the one maker of a PlacedTarget); after a lone <c>--</c> where its parser honours one
    /// (RunnerWords.With, which takes each placed - never a name unplaced - and never places it again); both where it reads
    /// a file of arguments after one too. The command's own targets
    /// stand where it gives them.
    /// </summary>
    [Theory]
    [InlineData("Path", "--add=1 ./-x ./@y z /w ./-v")]
    [InlineData("AfterEnds", "--add=1 -- -x @y z /w ./-v")]
    [InlineData("PathAfterEnds", "--add=1 -- ./-x ./@y z /w ./-v")]
    public void What_is_given_for_the_targets_stands_where_its_runner_reads_it_as_itself(string place, string line)
    {
        var options = Options with { Place = Enum.Parse<TargetPlace>(place) };
        var words = options.Read(["one", "--", "-own"]);
        string[] given = ["-x", "@y", "z", "/w", "./-v"];

        Assert.Equal(line, string.Join(' ', words.With(["--add=1"], [.. given.Select(options.Placed)])));
        Assert.Equal(line.Split(' ').Where(word => word is not ("--add=1" or "--")), given.Select(options.Placed).Select(target => target.Text));
        Assert.Equal(["--add=1", "--", "one", "-own"], words.With(["--add=1"]));
    }

    /// <summary>
    /// A runner that says nowhere it reads a name as itself is given none that begins as an option or a file of arguments
    /// does: that would be the harness's own fault, never a reading of the runner's.
    /// </summary>
    [Fact]
    public void A_runner_that_says_no_place_is_given_no_name_it_would_read_as_another()
    {
        var words = Options.Read(["one"]);

        Assert.Equal(["--add=1", "*", "x/-y", "x@y"], words.With(["--add=1"], [.. new[] { "*", "x/-y", "x@y" }.Select(Options.Placed)]));
        Assert.Equal(
            "'-x' would be read as an option or a file of arguments, and the runner given it says nowhere it is read as itself.",
            Assert.Throws<InvalidOperationException>(() => Options.Placed("-x")).Message);
        Assert.Equal(
            "'@x' would be read as an option or a file of arguments, and the runner given it says nowhere it is read as itself.",
            Assert.Throws<InvalidOperationException>(() => Options.Placed("@x")).Message);
    }

    /// <summary>The first option of a command that cannot be split is said by its name, with what it does; one that has none says nothing.</summary>
    [Fact]
    public void The_first_option_that_cannot_be_given_is_said()
    {
        var refused = new Dictionary<string, string> { ["--name"] = "which names", ["-b"] = "which begins" };

        Assert.Equal("its args give '-b', which begins", Options.Read(["-q", "-qb", "--name", "x"]).Refused(refused));
        Assert.Null(Options.Read(["-q", "name"]).Refused(refused));
    }

    /// <summary>An option whose words are parted by dashes is the one whose words are parted by capitals, but one that says no to another.</summary>
    [Theory]
    [InlineData("--test-name-pattern", "--testNamePattern")]
    [InlineData("--testNamePattern", "--testNamePattern")]
    [InlineData("--watch", "--watch")]
    [InlineData("--no-cache-dir", "--no-cache-dir")]
    [InlineData("--trailing-", "--trailing")]
    [InlineData("-t", "-t")]
    public void An_options_words_may_be_parted_by_dashes(string given, string named) => Assert.Equal(named, RunnerOptions.Camel(given));

    /// <summary>
    /// An option given by its beginning is the one that begins so, where one alone does; its whole name is that name, though
    /// another begins so too.
    /// </summary>
    [Theory]
    [InlineData("--filt", "--filter")]
    [InlineData("--log-j", "--log-junit")]
    [InlineData("--log", "--log")]
    [InlineData("--fil", "--filter")]
    [InlineData("--group", "--group")]
    [InlineData("--other", "--other")]
    [InlineData("-f", "-f")]
    public void An_option_may_be_given_by_its_beginning(string given, string named)
        => Assert.Equal(named, RunnerOptions.Begun(RunnerOptions.Set("--filter --group --log-junit"), RunnerOptions.Set("--groups --log-events -f"))(given));
}
