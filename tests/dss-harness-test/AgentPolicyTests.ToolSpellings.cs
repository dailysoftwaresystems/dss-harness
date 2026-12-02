using DssHarness.Core.Agents.Policy;

namespace DssHarness.Tests;

public sealed partial class AgentPolicyTests
{
    /// <summary>
    /// This tool is this tool however a .NET tool runner is told it: by its package's name with a version after @, the
    /// command dnx and dotnet tool exec run, its verbs are refused as the bare command's are, one read from a response file
    /// too - and a word that only begins with its name is another program.
    /// </summary>
    [Fact]
    public void ThisToolsVerbs_AreRefused_ByItsPackageAndVersionAsAToolRunnerIsToldThem()
    {
        using var ground = Ground();
        var policy = ground.Policy(worktreeRules: false);
        const string Refused = "'dssharness build' is refused: it reads a credential slot or writes this tool's own state or install, which no command of an "
            + "agent may - and where the agent's commands run inside the operating system's isolation, every slot is hidden there and the state "
            + "read-only - so a person runs it";

        foreach (var command in new[] { "dnx DssHarness@0.7.2 build --legs windows", "dotnet tool exec --version 0.7.2 DssHarness build", "dnx -y dssharness@0.7.2 build" })
        {
            Assert.Equal(
                ("the verbs that read a slot or write state", Refused),
                Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run(command)) is var denied ? (denied.Rule, denied.Reason) : default);
        }

        Assert.Contains(
            "its verb is in a file this does not read",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run("dnx DssHarness@0.7.2 @args.rsp")).Reason,
            StringComparison.Ordinal);
        Assert.NotEqual("the verbs that read a slot or write state", (policy.Run("dnx DssHarness.Extras@1.0.0 build") as AgentPolicyAnswer.Denied)?.Rule);
    }
}
