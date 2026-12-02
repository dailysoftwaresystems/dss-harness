using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

public sealed partial class AgentPolicyTests
{
    /// <summary>
    /// cmake's <c>-E env</c>, <c>-E time</c> and <c>-E chdir</c> each run the command after their own words, which meets
    /// every rule as itself: a push denied bare is denied through each, and through each inside a runner; <c>-E env</c>'s
    /// pairs are the command's environment as env's are; and a change of the environment this does not read is undecided.
    /// </summary>
    [Fact]
    public void CMakesCommandsThatRunAnother_MeetTheRulesOnWhatTheyRun()
    {
        using var ground = Ground();
        var policy = ground.Policy(web: false);

        foreach (var command in new[]
        {
            "cmake -E env CTEST_OUTPUT_ON_FAILURE=1 git push origin main",
            "cmake -E env --unset=CC -- git push origin main",
            "cmake -E time git push origin main",
            "cmake -E chdir . git push origin main",
            "stdbuf -o0 cmake -E time git push origin main",
        })
        {
            Assert.Equal("Run(git push *)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run(command)).Rule);
        }

        Assert.Equal(
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run("env GIT_CONFIG_COUNT=1 git log")).Rule,
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run("cmake -E env GIT_CONFIG_COUNT=1 git log")).Rule);
        Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run("cmake -E env --modify PATH=path_list_prepend:/tmp git log")).Rule);
    }

    /// <summary>
    /// cmake's <c>-E chdir</c> starts what it runs in the directory it names, followed as a cd is, through a runner too: a
    /// Claude Code directory beneath the home is reached by it as by a cd, each path after it read where it goes.
    /// </summary>
    [Fact]
    public void CMakesChdir_IsFollowedAsACdIs()
    {
        foreach (var platform in new[] { PlatformId.Linux, PlatformId.Windows })
        {
            using var ground = Ground(platform);
            var policy = ground.Policy(home: Path.GetDirectoryName(ground.ClaudeDirectory));
            var credentials = $"{Path.GetFileName(ground.ClaudeDirectory)}/.credentials.json";

            foreach (var command in new[] { $"cmake -E chdir ~ cat {credentials}", $"stdbuf -o0 cmake -E chdir ~ cat {credentials}" })
            {
                var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Run(command));

                Assert.Equal(
                    ("the Claude Code directories", $"'{credentials}' lies in a Claude Code directory this run reads: no command of an agent touches one"),
                    (denied.Rule, denied.Reason));
            }
        }
    }
}
