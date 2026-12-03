using DssHarness.Core.Agents.Policy;

namespace DssHarness.Tests;

public sealed partial class AgentPolicyTests
{
    /// <summary>
    /// A wrapper's own options are read by its own grammar and never as the program it runs, so a push denied bare is denied
    /// through each spelling of them - nice's glued, long, signed and ended niceness, nohup's end, exec's name and flags, GNU
    /// time's format, output and flags, bash's own time's -p and -- before a command or a group, timeout's duration in any form, command's and builtin's end, busybox's applet - xargs'
    /// own options in a cluster, xargs within xargs, through cross-env's pairs, as through env's, read by cross-env's own
    /// pattern, and through the command line cross-env-shell hands a shell, its words rewritten as cross-env rewrites them, a
    /// runner's too; and through a command ssh's -o runs, given before its destination or after it. An option a whole
    /// grammar does not name - a wrapper's, a runner's, ssh's, wsl's - is undecided: another of its name may take it with a
    /// value, and what it runs would be another word; so is a word cross-env rewrites before it runs it. A runner's option
    /// whose value one version takes from the next word and another does not, given none in its own word, leaves every
    /// word after it a program it may run: nsenter 2.39.3 runs the git push of 'nsenter -W git push', refused as one.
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
            "time -- git push origin main", "time -p -- { git push origin main; }", "time \"-v\" git push origin main",
            "timeout .5 git push origin main", "timeout -s KILL 1e3 git push origin main", "command -- git push origin main",
            "command -p -- git push origin main", "builtin -- git push origin main", "busybox nice -n10 git push origin main",
            "cross-env CI=1 git push origin main", "stdbuf -o0 nice -n10 git push origin main", "xargs -0n 1 git push origin main",
            "xargs xargs git push origin main", "cross-env --x=1 git push origin main", "cross-env-shell 'git push origin main'",
            "cross-env-shell \"echo 'x; git push origin main'\"", "setsid cross-env-shell 'git push origin main'",
            "ssh host -o ProxyCommand='git push origin main' true", "nsenter -W/w git push origin main",
            "strace --quiet --verbose all git push origin main", "nsenter -W git push origin main",
        })
        {
            Assert.True(policy.Run(command) is AgentPolicyAnswer.Denied { Rule: "Run(git push *)" }, $"'{command}' was not refused as git push");
        }

        foreach (var command in new[]
        {
            "nice -x git push origin main", "nohup -n git push origin main", "time --frob git push origin main",
            "cross-env \"gi't\" push origin main", "stdbuf cross-env \"gi't\" push origin main", "ssh -j host true",
            "wsl --frob git push origin main", "watch -j git push origin main", "xargs -I{} xargs -I% git push {} %",
        })
        {
            Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run(command)).Rule);
        }

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Run("nice -n10 git status"));
    }
}
