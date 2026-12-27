using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary><c>keep_standing</c> as an agent meets it: offered where the run gives it, whatever the step may do, and answered as kept.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// keep_standing is offered where the run gives it, to a step of any capability, and nowhere else; what is given stands as
    /// the call's own record, and a blank field is told by name, for it says nothing to go on from.
    /// </summary>
    [Fact]
    public async Task KeepStanding_IsOfferedWhereTheRunGivesIt_AndRefusesABlankField()
    {
        var runtime = Open(standing: true);

        Assert.Contains(AgentTools.KeepStanding, runtime.Tools.Select(tool => tool.Name));
        Assert.Contains(AgentTools.KeepStanding, Open(capabilities: [AgentCapability.Web], standing: true).Tools.Select(tool => tool.Name));
        Assert.DoesNotContain(AgentTools.KeepStanding, Open().Tools.Select(tool => tool.Name));

        var kept = await Call(runtime, AgentTools.KeepStanding, "kept", ("done", "the parser"), ("left", "the printer"), ("next", "print one line"));
        Assert.Equal((true, "kept; it stands until you keep it anew"), (kept.Ok, kept.Text));

        var blank = await Call(runtime, AgentTools.KeepStanding, "blank", ("done", " "), ("left", "the printer"), ("next", ""), ("decided", "\n"));
        Assert.Equal((false, "'done', 'next' and 'decided' are blank: say it, or leave 'decided' out; what you kept before stands"), (blank.Ok, blank.Text));
        Assert.False((await Call(runtime, AgentTools.KeepStanding, "short", ("done", "the parser"))).Ok);
    }
}
