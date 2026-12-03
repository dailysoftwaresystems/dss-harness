using DssHarness.Core.Agents.Policy;

namespace DssHarness.Tests;

public sealed partial class AgentPolicyTests
{
    /// <summary>
    /// A wrapper's own options are read by its own grammar and never as the program it runs, so a push denied bare is denied
    /// through each spelling of them - nice's glued, long, signed and ended niceness, nohup's end, exec's name and flags, GNU
    /// time's format, output and flags, timeout's duration in any form, command's and builtin's end, busybox's applet - xargs'
    /// own options in a cluster, and through cross-env's pairs, as through env's. An option a wrapper's whole grammar does not name is undecided: another
    /// of its name may take it with a value, and what it runs would be another word.
    /// </summary>
    [Fact]
    public void AWrappersOwnOptions_NeverHideWhatItRunsFromTheRules()
    {
        using var ground = Ground();
        var policy = ground.Policy(web: false);

        Assert.Equal("Run(git push *)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run("git push origin main")).Rule);

        foreach (var command in new[]
        {
            "nice -n10 git push origin main", "nice --adjustment=5 git push origin main", "nice --adj 5 git push origin main",
            "nice -+5 git push origin main", "nice -- git push origin main", "nohup -- git push origin main",
            "exec -a x git push origin main", "exec -l -- git push origin main",
            "time -v git push origin main", "time -f %e git push origin main", "time -o t.txt git push origin main",
            "timeout .5 git push origin main", "timeout -s KILL 1e3 git push origin main", "command -- git push origin main",
            "command -p -- git push origin main", "builtin -- git push origin main", "busybox nice -n10 git push origin main",
            "cross-env CI=1 git push origin main", "stdbuf -o0 nice -n10 git push origin main", "xargs -0n 1 git push origin main",
        })
        {
            Assert.True(policy.Run(command) is AgentPolicyAnswer.Denied { Rule: "Run(git push *)" }, $"'{command}' was not refused as git push");
        }

        foreach (var command in new[] { "nice -x git push origin main", "nohup -n git push origin main", "time --frob git push origin main" })
        {
            Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run(command)).Rule);
        }

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Run("nice -n10 git status"));
    }
}
