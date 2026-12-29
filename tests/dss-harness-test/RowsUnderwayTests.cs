namespace DssHarness.Tests;

public sealed class RowsUnderwayTests
{
    /// <summary>
    /// Each row is in the file as it starts and as it ends, before anything closes it: what a program the system ends leaves.
    /// A name of several lines stays on one, for a line is one row.
    /// </summary>
    [Fact]
    public void EachRow_IsInTheFileAsItStartsAndEnds_WhileItIsStillOpen()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("rows.txt", "+ old A row of an earlier run\n");
        using var rows = new RowsUnderway(path);

        rows.Started("a1", "Suite.One.Row(text: \"x\")");
        rows.Started("b2", "Suite.Two.Row(text: \"y\nz\")");
        rows.Ended("a1");

        using var reading = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.Equal(
            $"= {Environment.ProcessId}\n+ a1 Suite.One.Row(text: \"x\")\n+ b2 Suite.Two.Row(text: \"y z\")\n- a1\n",
            reading.ReadToEnd());
    }

    /// <summary>The shard's suite is told where to note its rows, and the step that reads them runs where it failed.</summary>
    [Fact]
    public void TheMatrix_NotesItsRows_WhereTheStepAfterReadsThem()
    {
        Assert.Contains($"{RowsUnderway.Variable}: ${{{{ runner.temp }}}}/rows.txt", WorkflowFiles.StepNamed("test.yml", "Test"));

        var reads = WorkflowFiles.StepNamed("test.yml", "Rows cut off");
        Assert.Contains("if: failure()", reads);
        Assert.Contains("rows=\"$RUNNER_TEMP/rows.txt\"", reads);
    }
}
