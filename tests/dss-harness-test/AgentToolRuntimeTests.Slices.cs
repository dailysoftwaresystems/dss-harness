using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary><c>list_slices</c> as an agent meets it: offered where the run gives it to a step that reads, answered by the run's look.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// list_slices is offered where the run gives the look and the step reads, and nowhere else; its answer is the look's
    /// lines, masked, and a run whose records do not read is a failed call that says why.
    /// </summary>
    [Fact]
    public async Task ListSlices_IsOfferedToAStepThatReadsWhereTheRunGivesIt_AndAnswersTheLookMasked()
    {
        var gone = false;
        Func<CancellationToken, Task<IReadOnlyList<string>>> look = _ => gone
            ? throw new HarnessException(HarnessExit.Refused, "orchestrator 'o1' is gone, s3cr3t-value")
            : Task.FromResult<IReadOnlyList<string>>(["lexer (at work): Reads s3cr3t-value", "  owns: src/lexer.c"]);
        var runtime = Open(mask: new Masking("s3cr3t-value", "***"), slices: look);

        Assert.Contains(AgentTools.ListSlices, runtime.Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.ListSlices, Open(capabilities: [AgentCapability.Web], slices: look).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.ListSlices, Open().Tools.Select(tool => tool.Name));

        var told = await Call(runtime, AgentTools.ListSlices, "told");
        Assert.Equal((true, "lexer (at work): Reads ***\n  owns: src/lexer.c"), (told.Ok, told.Text));

        gone = true;
        var failed = await Call(runtime, AgentTools.ListSlices, "failed");
        Assert.Equal((false, "orchestrator 'o1' is gone, ***"), (failed.Ok, failed.Text));
    }
}
