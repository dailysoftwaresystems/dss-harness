using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The exit codes topic gives the run verbs' own code - a question waiting is 1, which a wrapper that retries 21 would
    /// otherwise loop on - beside what else a session ends with, from the constants the session exits by: a file failure
    /// the harness met (16), a refusal or a place (13) and a defect (70) among them, as a session ends so - and a start's
    /// own: a declared workflow that does not hold (12), a check of it that could not run in that check's code - git missing
    /// (14), the forge not reached with nothing standing in or git's answer unread (20, never the 21 a wrapper would retry),
    /// the fetch's scratch directory not made (16), a file of the workflow cache the disk would not give or write (16), the
    /// cache's own work not done (its own code). The orchestrators
    /// topic, the README and the architecture say the same list.
    /// </summary>
    [Fact]
    public void ExitCodeTopic_SaysARunPausedOnAQuestionExitsOne()
    {
        var result = HelpText.Of("exit-codes");

        Assert.Contains($"  {FlowService.RunCommand}, {FlowService.ResumeCommand}, {FlowService.AnswerCommand}", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"      {FlowExit.Paused}  paused: a question waits - a step's, or the budget's at its reserve - for {FlowService.AnswerCommand}", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains(
            $"A session otherwise ends {HarnessExit.Success} done, {HarnessExit.CommandFailed} failed, {HarnessExit.Incomplete} failed where every failure that ended it "
                + $"was incomplete after its retries, {HarnessExit.Cancelled} at a safe pause or a stop, {HarnessExit.FileFailed} where a file the harness met "
                + $"failed - a full disk as it wrote the run's state - or its own memory ran out, {HarnessExit.Refused} where a refusal or a place it could not see past ended it, "
                + $"and {HarnessExit.InternalError} where a defect did; a start whose declared workflow does not hold ends {HarnessExit.ConfigInvalid}, "
                + $"and one whose check of it could not run in that check's own code ({HarnessExit.ToolMissing} where git is missing for a remote use's "
                + $"fetch, {HarnessExit.CommandFailed} where the forge was not reached with nothing standing in or git failed otherwise or answered "
                + $"what does not read, {HarnessExit.FileFailed} where the scratch directory the fetch's clone is made in could not be made, "
                + $"{HarnessExit.FileFailed} where the disk would not give or write a file of the workflow cache, {WorkflowCache.FailedExit} where the "
                + "cache's own work could not be done)",
            Prose.Words(result.StandardOutput),
            StringComparison.Ordinal);

        // The same list in the orchestrators topic, the README and the architecture.
        Assert.Contains(
            $"a start whose declared workflow does not hold ends {HarnessExit.ConfigInvalid}, and one whose check of it could not run in that check's "
                + $"own code ({HarnessExit.ToolMissing} where git is missing for a remote use's fetch, {HarnessExit.CommandFailed} where the forge was not "
                + $"reached with nothing standing in or git failed otherwise or answered what does not read, {HarnessExit.FileFailed} where the "
                + $"scratch directory the fetch's clone is made in could not be made, {HarnessExit.FileFailed} where the disk would not give or write "
                + $"a file of the workflow cache, {WorkflowCache.FailedExit} where the cache's own work could not be done)",
            Prose.Words(HelpText.Of("orchestrators").StandardOutput),
            StringComparison.Ordinal);
        Assert.Contains(
            "`16` a file the harness met that failed, a full disk as it wrote the run's state, or its own memory that ran out, `13` a refusal or a place it could not see past, `70` a "
                + "defect, `12` a declared workflow that does not hold, and a check of it that could not run in that check's own code (`14` where git is "
                + "missing for a remote use's fetch, `20` where the forge was not reached with nothing standing in or git failed otherwise or answered "
                + "what does not read, `16` where the scratch directory the fetch's clone is made in could not be made, `16` where the disk would not "
                + "give or write a file of the workflow cache, `21` where the cache's own work could not be done);",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "`13` where a refusal or a place it could not see past ended it, and `70` where a defect did; a start whose declared workflow does not "
                + "hold ends `12`, and one whose check of it could not run in that check's own code (`14` where git is missing for a remote use's fetch, "
                + "`20` where the forge was not reached with nothing standing in or git failed otherwise or answered what does not read, `16` where "
                + "the scratch directory the fetch's clone is made in could not be made, `16` where the disk would not give or write a file of the "
                + "workflow cache, `21` where the cache's own work could not be done).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The exit codes topic, and the table the architecture keeps by hand, say that 21 is also an update of a program begun
    /// and not finished - not finished within its bound, or its download not reached - which both updaters exit with: a
    /// code whose words named only a leg, a set-up and an agent's verbs was what each updater answered differently. And
    /// that it is a remote workflow's fetch not finished within its bound and the workflow cache not named, its lock not taken
    /// or a record of its own not read as it writes it - a file of it the disk would not give or write 16 - which the cache's
    /// commands, validate-workflow and export-workflow exit with.
    /// </summary>
    [Fact]
    public void ExitCodeTopic_SaysAnUpdateStoppedPartWayIsIncomplete()
    {
        Assert.Equal(HarnessExit.Incomplete, WorkflowCache.FailedExit);

        const string Said = "or a deletion, a fold, a hand-over, a move of an agent's base or an update of a program stopped part way (not "
            + "finished within its bound, or its download not reached), or a remote workflow's fetch was not finished within its "
            + "bound, or the workflow cache could not be named or a record of its own does not read as it writes it (a file "
            + "of it the disk would not give or write is 16)";

        Assert.Contains(Said, Prose.Words(HelpText.Of("exit-codes").StandardOutput), StringComparison.Ordinal);
        Assert.Contains($"| {HarnessExit.Incomplete} | Ran with nothing failing, but a leg reached no verdict or left a set-up it brought up running, {Said};", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExitCodeTopic_DocumentsEverySharedExitCode()
    {
        var result = HelpText.Of("exit-codes");

        // Generated from the constants, so a new exit code cannot ship undocumented.
        foreach (var description in HarnessExit.All)
        {
            Assert.Contains(description.Name, result.StandardOutput, StringComparison.Ordinal);
            Assert.Contains(
                description.Code.ToString(CultureInfo.InvariantCulture),
                result.StandardOutput,
                StringComparison.Ordinal);
        }
    }

    /// <summary>The overview lists update-tool among the commands a machine is set up with.</summary>
    [Fact]
    public async Task TheOverview_ListsUpdateTool()
    {
        var result = HelpText.Of(null);

        Assert.Contains("  dssharness update-tool             Update this machine's DssHarness, while none runs here", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overview_ExplainsTheGlobalOptions()
    {
        var result = HelpText.Of(null);

        Assert.Contains("--directory", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("--verbose", result.StandardOutput, StringComparison.Ordinal);
    }
}
