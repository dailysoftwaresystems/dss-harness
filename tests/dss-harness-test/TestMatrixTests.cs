using System.Text.RegularExpressions;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// What the workflow that runs this suite on every runner says of how it shares the suite out: nothing here runs it, so
/// what it says is what a test of it can hold.
/// </summary>
public sealed class TestMatrixTests
{
    /// <summary>
    /// Every shard of a run runs the classes the run's one deal handed it: the deal job, which the matrix needs, deals
    /// every runner's shards before any starts and gives the matrix as its output, and a shard reads its classes from
    /// that deal, never from a dealing or a listing of its own. A shard that deals itself reads whichever times another
    /// shard of the same run has just saved, so two shards of one runner dealt from different numbers run a class
    /// twice, or never, while the check goes green, and a failed shard run again deals itself anew.
    /// </summary>
    [Fact]
    public void EveryShard_RunsTheClassesTheRunsOneDealHandedIt()
    {
        var deal = WorkflowFiles.Job("test.yml", "deal");
        var test = WorkflowFiles.Job("test.yml", "test");

        Assert.Contains("matrix: ${{ steps.deal.outputs.matrix }}", deal);
        Assert.Contains("echo \"matrix={\\\"include\\\":[$matrix]}\" >> \"$GITHUB_OUTPUT\"", WorkflowFiles.StepNamed("test.yml", "Deal"));
        Assert.Contains("needs: deal", test);
        Assert.Contains("matrix: ${{ fromJSON(needs.deal.outputs.matrix) }}", test);

        // The deal reaches each shard as the artifact the deal job hands on, read before the suite runs.
        Assert.Contains("name: test-deal", WorkflowFiles.StepNamed("test.yml", "Hand on the deal"));
        Assert.Contains("name: test-deal", test);

        var shard = WorkflowFiles.StepNamed("test.yml", "Test");

        Assert.All(shard, line => Assert.Contains(line, test));
        Assert.Contains("--filter-class \"$@\"", shard);
        Assert.Contains("RUNS_ON: ${{ matrix.os }}", shard);
        Assert.Contains("SHARD: ${{ matrix.shard }}", shard);
        Assert.Contains("done < \"$deal/shards/$RUNS_ON/$SHARD.txt\"", shard);
        Assert.DoesNotContain(test, line => line.Contains("--xunit-list", StringComparison.Ordinal) || line.Contains("--list-tests", StringComparison.Ordinal));
    }

    /// <summary>
    /// The times a deal weighs are read once a run, by the deal alone, and kept once, by the job after every shard -
    /// whether the shards passed or not - under the key the next run's deal restores by: no shard reads or writes them,
    /// so no shard of a run is dealt from a file another shard of it wrote.
    /// </summary>
    [Fact]
    public void OnlyTheDealReadsTheTimes_AndOnlyTheJobAfterTheShardsKeepsThem()
    {
        const string Key = "key: test-class-times-${{ github.run_id }}-${{ github.run_attempt }}";
        var lines = WorkflowFiles.Lines("test.yml").Select(line => line.Trim()).ToList();
        var deal = WorkflowFiles.Job("test.yml", "deal");
        var times = WorkflowFiles.Job("test.yml", "times");

        Assert.Contains(Assert.Single(lines, line => line.Contains("actions/cache/restore@", StringComparison.Ordinal)), deal);
        Assert.Contains(Assert.Single(lines, line => line.Contains("actions/cache/save@", StringComparison.Ordinal)), times);
        Assert.Contains(Key, deal);
        Assert.Contains("restore-keys: test-class-times-", deal);
        Assert.Contains(Key, times);
        Assert.Contains("needs: [deal, test]", times);
        Assert.Contains("if: always() && needs.deal.result == 'success'", times);
    }

    /// <summary>
    /// A class the deal would leave out, or deal twice, fails the run rather than pass unrun: the deal holds the suite's
    /// two listings - its classes, and its tests by name - to one set of classes, and each runner's shards to every class
    /// once, each shard one at least, and ends the job, saying why, where any of them does not hold.
    /// </summary>
    [Fact]
    public void AClassTheDealWouldLeaveOut_FailsTheRun()
    {
        var deal = WorkflowFiles.StepNamed("test.yml", "Deal").ToList();

        foreach (var check in new[]
        {
            "if ! cut -d ' ' -f 2 \"$deal/tests.txt\" | LC_ALL=C sort | cmp -s - \"$deal/classes.txt\"; then",
            "if [ ! -s \"$deal/shards/$os/$shard.txt\" ]; then",
            "if ! cat \"$deal/shards/$os\"/*.txt | LC_ALL=C sort | cmp -s - \"$deal/classes.txt\"; then",
        })
        {
            var at = deal.IndexOf(check);

            Assert.True(at >= 0, $"The deal does not check: {check}");
            Assert.StartsWith("echo \"::error::", deal[at + 1], StringComparison.Ordinal);
            Assert.Equal("exit 1", deal[at + 2]);
        }
    }

    /// <summary>
    /// The deal, run as the job runs it over a suite of five classes: by the times the last run kept; by the repository's own
    /// where that run kept none; and by the tests each class holds where the repository has no file, or one nobody can read.
    /// A line of the repository's that is no seconds and a class, or names a class that is gone, ends no deal, and a class it does not
    /// name weighs its tests at what a test it times took. A deal always holds every class once.
    /// </summary>
    /// <param name="kept">The times the last run kept, a line each.</param>
    /// <param name="held">The times the repository holds, a line each; null for no file.</param>
    /// <param name="by">What the deal says it dealt by.</param>
    /// <param name="first">The classes of the first shard.</param>
    /// <param name="second">The classes of the second.</param>
    [Theory]
    [InlineData("", null, "the tests each class holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("", "1.0 Suite.Many|90 Suite.One|2.5 Suite.Two|1 Suite.Few|1 Suite.Outer+Inner", "the times the repository holds", "Suite.One", "Suite.Few Suite.Many Suite.Outer+Inner Suite.Two")]
    [InlineData("", "?? Suite.One|<<<<<<< ours|90|Suite.One|9e9 Suite.One|-5 Suite.Two|", "the tests each class holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("", "900 Suite.Gone|40 Suite.One|no line of it|2 Suite.Few", "the times the repository holds", "Suite.Many", "Suite.Few Suite.One Suite.Outer+Inner Suite.Two")]
    [InlineData("90 Suite.Two|1 Suite.Many|1 Suite.One|1 Suite.Few|1 Suite.Outer+Inner", "90 Suite.One", "the times the last run kept", "Suite.Two", "Suite.Few Suite.Many Suite.One Suite.Outer+Inner")]
    public async Task TheDeal_IsByTheTimesKept_ThenTheRepositorys_ThenTheTestsHeld(string kept, string? held, string by, string first, string second)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The deal runs on Linux.");

        using var temp = new TempDirectory();
        var deal = temp.WriteFile("deal.sh", WorkflowFiles.Script("test.yml", "Deal"));
        var suite = temp.WriteFile(
            "build/bin/dss-harness-test/release/dss-harness-test",
            """
            #!/bin/sh
            if [ "$1" = --xunit-list ]; then
              printf 'Suite.Few\nSuite.Many\nSuite.One\nSuite.Outer+Inner\nSuite.Two\n'
            else
              printf '  Suite.Few.A\n  Suite.One.A\n  Suite.Outer+Inner.A\n  Suite.Two.A\n'
              for at in 1 2 3 4 5 6 7 8 9; do printf '  Suite.Many.Holds(at: %s)\n' "$at"; done
            fi
            """.ReplaceLineEndings("\n"));

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(suite, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        if (kept.Length > 0)
        {
            temp.WriteFile("runner/test-times/ubuntu-latest.txt", kept.Replace('|', '\n') + "\n");
        }

        if (held is not null)
        {
            temp.WriteFile(".github/test-times/ubuntu-latest.txt", held.Replace('|', '\n') + "\n");
        }

        var ran = await new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = "bash",
                Arguments = [deal],
                WorkingDirectory = temp.Path,
                Environment = new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["RUNNER_TEMP"] = temp.Combine("runner"),
                    ["RUNNERS"] = "ubuntu-latest 2  # Linux\n",
                    ["GITHUB_OUTPUT"] = temp.Combine("output"),
                },
            },
            TestContext.Current.CancellationToken);

        Assert.True(ran.ExitCode == 0, ran.StandardOutput + ran.StandardError);
        Assert.Contains($"of 5 test classes, dealt by {by}.", ran.StandardOutput, StringComparison.Ordinal);
        Assert.Equal(first.Split(' '), Shard(1));
        Assert.Equal(second.Split(' '), Shard(2));

        string[] Shard(int number) => [.. File.ReadAllLines(temp.Combine("runner", "test-deal", "shards", "ubuntu-latest", $"{number}.txt")).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// No awk of the matrix's is handed a value through <c>-v</c>, which reads the escapes in it: on Windows the runner's
    /// temporary directory, <c>D:\a\_temp</c>, comes through as <c>D:</c>, a bell and <c>_temp</c>, the files under it are
    /// never read, and every class weighs alike while nothing says so. Each file reaches awk as an operand, which it opens
    /// as named and fails on where it cannot, and each number through its environment.
    /// </summary>
    [Fact]
    public void NoAwkOfTheMatrix_IsHandedAValueThroughV()
    {
        var lines = WorkflowFiles.Lines("test.yml");

        // The matrix deals with awk at all, or the rule below holds of nothing.
        Assert.Contains(lines, line => Regex.IsMatch(line, @"\bawk\s+'"));
        Assert.DoesNotContain(lines, line => Regex.IsMatch(line, @"\bawk(\s+-\S+)*\s+-v\b"));
    }
}
