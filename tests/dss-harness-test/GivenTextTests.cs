using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How a choice of tests is divided over as many command lines as hold it, none of it cut or left out.</summary>
public sealed class GivenTextTests
{
    /// <summary>A line cmd.exe reads holds less than one that starts a program: a batch file's, and one a shell may be given.</summary>
    [Theory]
    [InlineData("runner", false, GivenText.Longest)]
    [InlineData("runner.exe", false, GivenText.Longest)]
    [InlineData("runner", true, GivenText.LongestForAShell)]
    [InlineData("runner.cmd", false, GivenText.LongestForAShell)]
    [InlineData("C:/tools/runner.BAT", false, GivenText.LongestForAShell)]
    public void A_line_a_shell_reads_holds_less(string program, bool shell, int room)
        => Assert.Equal(room, GivenText.RoomOf(new TestCommand(program, [], new EnvironmentVariables()), shell));

    /// <summary>An argument takes its own length, what stands around it, and what a shell's escapes add to each character it reads as its own.</summary>
    [Fact]
    public void An_argument_takes_what_stands_around_it_and_a_shells_escapes()
    {
        Assert.Equal(GivenText.LengthOf("abcd"), GivenText.LengthOf("ab") + 2);
        Assert.InRange(GivenText.LengthOf(string.Empty), 3, 20);
        Assert.Equal(GivenText.LengthOf("abc") + (" !%^&()<>|\"".Length * 3), GivenText.LengthOf("abc !%^&()<>|\"") - " !%^&()<>|\"".Length);

        // A part of an argument - a name among those one filter joins - takes its shell's escapes and nothing around it.
        Assert.Equal(3, GivenText.LengthWithin("abc"));
        Assert.Equal(" !%^&()<>|\"".Length * 4, GivenText.LengthWithin(" !%^&()<>|\""));
        Assert.Equal(GivenText.LengthWithin("a b") + GivenText.LengthOf(string.Empty), GivenText.LengthOf("a b"));
    }

    /// <summary>The units that must run together are one part, where the first of them stood, and every other is one alone.</summary>
    [Fact]
    public void Units_that_run_together_are_one_part()
    {
        var parts = GivenText.Whole([Unit("a"), Unit("b", "x"), Unit("c"), Unit("d", "x"), Unit("e", "a")]);

        Assert.Equal([["a"], ["b", "d"], ["c"], ["e"]], parts.Select(part => part.Select(unit => unit.Name)));
    }

    /// <summary>
    /// As many are given in each run as its line holds, in order, and each once; those that must run together are given in
    /// one, though that leaves room in the one before. Where they are joined in one argument, what stands around them there
    /// takes its room once a run, with that argument's own blank and quotes.
    /// </summary>
    [Fact]
    public void Each_run_is_given_what_its_line_holds()
    {
        var made = new List<string>();
        var runs = GivenText.Runs(
            "a runner",
            [Unit("aa"), Unit("bb", "x"), Unit("cc", "x"), Unit("dd"), Unit("ee")],
            unit => unit.Name.ToUpperInvariant(),
            room: GivenText.LengthOf("--filter=") + 6,
            given =>
            {
                made.Add(string.Join(' ', given));
                return new ShardRun(new TestCommand("runner", given, new EnvironmentVariables()), made.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            },
            joined: ("--filter=", given => given.Length));

        Assert.Equal(["AA BB CC", "DD EE"], made);
        Assert.Equal([("1", "AA BB CC"), ("2", "DD EE")], runs.Select(run => (run.Results, string.Join(' ', run.Command.Arguments))));

        made.Clear();
        GivenText.Runs("a runner", [Unit("aa"), Unit("bb", "x"), Unit("cc", "x")], unit => unit.Name, room: GivenText.LengthOf(string.Empty) + 5, Run, joined: (string.Empty, given => given.Length));

        Assert.Equal(["aa", "bb cc"], made);

        ShardRun Run(IReadOnlyList<string> given)
        {
            made.Add(string.Join(' ', given));
            return new ShardRun(new TestCommand("runner", given, new EnvironmentVariables()), string.Empty);
        }
    }

    /// <summary>Where nothing says what joins them, each is an argument of its own, with what stands around one.</summary>
    [Fact]
    public void Each_is_an_argument_where_nothing_says_otherwise()
    {
        var room = GivenText.LengthOf("aa") * 2;
        var made = 0;

        GivenText.Runs(
            "a runner",
            [Unit("aa"), Unit("bb"), Unit("cc")],
            unit => unit.Name,
            room,
            given =>
            {
                made++;
                return new ShardRun(new TestCommand("runner", given, new EnvironmentVariables()), string.Empty);
            });

        Assert.Equal(2, made);
    }

    /// <summary>What no line holds is refused, one by what it is and several that must run together by how many, and no run is made.</summary>
    [Theory]
    [InlineData(null, "'bbbbbbb' is")]
    [InlineData("x", "2 of the files it is to test, which it can be given only together, are")]
    public void What_no_line_holds_is_refused(string? together, string named)
    {
        var refused = Assert.Throws<HarnessException>(() => GivenText.Runs(
            "a runner",
            together is null ? [Unit("a"), Unit("bbbbbbb")] : [Unit("a"), Unit("bbbb", together), Unit("cccc", together)],
            unit => unit.Name,
            room: GivenText.LengthOf(string.Empty) + 6,
            _ => throw new InvalidOperationException("A run was made."),
            joined: (string.Empty, given => given.Length)));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"a runner is told on its command line what to test, and {named} longer than one command line holds. Nothing of them was run."),
            (refused.ExitCode, refused.Message));
    }

    private static TestUnit Unit(string name, string? together = null) => new(name, []) { Together = together };
}
