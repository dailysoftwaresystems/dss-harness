using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// What <c>agentPolicy</c> says of an agent's commands - the names a child is given back, and how long a command runs where
/// its call names no time - reaches every engine run: read once by the builder of each kind of ground, a step's and a
/// side-task's, and carried by the step's request from its ground; the defaults where the configuration says nothing, and
/// where a step has no ground.
/// </summary>
public sealed class AgentCommandSettingsTests
{
    private static readonly AgentPolicyConfig Policy = new() { KeepEnvironment = ["NPM_TOKEN"], CommandTimeoutSeconds = 600 };

    /// <summary>A step's ground carries what the configuration says of its commands, and so does the step's request.</summary>
    [Fact]
    public void AStepsGround_CarriesWhatTheConfigurationSaysOfItsCommands_AndSoDoesItsRequest()
    {
        var ground = AgentStepGround.Of(
            new HarnessConfig { AgentPolicy = Policy },
            definition: null,
            new WorkflowStep { Name = "plan", Type = "reason", Prompt = "prompts/plan.md" },
            new AgentWorkspace("C:/trees/w1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/w1", "C:/source/repo/.orchestrators/r1"),
            webSearchGiven: false,
            claudeDirectories: [],
            credentialPlaces: []);
        var step = Step() with { Ground = ground };

        Assert.Equal(["NPM_TOKEN"], ground.Commands.KeepEnvironment);
        Assert.Equal(600, ground.Commands.CommandTimeoutSeconds);
        Assert.Same(ground.Commands, step.Commands);
    }

    /// <summary>A side-task's ground carries what the configuration says of its commands.</summary>
    [Fact]
    public void ASideTasksGround_CarriesWhatTheConfigurationSaysOfItsCommands()
    {
        using var main = new TempDirectory();

        var ground = SideTaskPolicy.Ground(new HarnessLayout(main.Path, main.Path), new HarnessConfig { AgentPolicy = Policy }, [], []);

        Assert.Equal(["NPM_TOKEN"], ground.Commands.KeepEnvironment);
        Assert.Equal(600, ground.Commands.CommandTimeoutSeconds);
    }

    /// <summary>Where the configuration says nothing of an agent's commands, and where a step has no ground, the defaults hold.</summary>
    [Fact]
    public void WhereNothingIsSaid_TheDefaultsHold()
    {
        using var main = new TempDirectory();

        Assert.Same(AgentCommandSettings.Default, Step().Commands);
        Assert.Equal(
            (0, (int?)null),
            SideTaskPolicy.Ground(new HarnessLayout(main.Path, main.Path), new HarnessConfig(), [], []).Commands is var commands
                ? (commands.KeepEnvironment.Count, commands.CommandTimeoutSeconds)
                : default);
    }

    /// <summary>A step's request with no ground, as the engine makes one.</summary>
    private static AgentStepRequest Step()
        => new(
            "r1",
            "a1",
            "s1",
            Attempt: 1,
            AgentDefinition: null,
            Provider: null,
            Client: null,
            Tier: null,
            Model: "claude-opus-5-5",
            Effort: null,
            Fallback: null,
            SystemPrompt: "be terse",
            Prompt: "do it",
            ResumeTemplate: null,
            new AgentWorkspace(null, "C:/runs/r1/work", "C:/source/repo", [], "C:/runs/r1/work", "C:/source/repo/.orchestrators/r1"),
            Output: null,
            Conversation: null,
            new AgentLimits(10, null, null, null),
            Mask: null);
}
