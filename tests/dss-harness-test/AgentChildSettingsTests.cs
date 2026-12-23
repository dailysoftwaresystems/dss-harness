using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// What <c>agentPolicy</c> says of an agent's children - the names a child is given back - reaches every engine run: read
/// once by the builder of each kind of ground, a step's and a side-task's, and carried by the step's request from its
/// ground; the defaults where the configuration says nothing, and where a step has no ground.
/// </summary>
public sealed class AgentChildSettingsTests
{
    private static readonly AgentPolicyConfig Policy = new() { KeepEnvironment = ["NPM_TOKEN"] };

    /// <summary>A step's ground carries what the configuration says of its children, and so does the step's request.</summary>
    [Fact]
    public void AStepsGround_CarriesWhatTheConfigurationSaysOfItsChildren_AndSoDoesItsRequest()
    {
        var ground = AgentStepGround.Of(
            new HarnessConfig { AgentPolicy = Policy },
            definition: null,
            new WorkflowStep { Name = "plan", Type = "reason", Prompt = "prompts/plan.md" },
            new AgentWorkspace("C:/trees/w1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/w1", "C:/source/repo/.orchestrators/r1"),
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var step = Step() with { Ground = ground };

        Assert.Equal(["NPM_TOKEN"], ground.Child.KeepEnvironment);
        Assert.Same(ground.Child, step.Child);
    }

    /// <summary>A side-task's ground carries what the configuration says of its children.</summary>
    [Fact]
    public void ASideTasksGround_CarriesWhatTheConfigurationSaysOfItsChildren()
    {
        using var main = new TempDirectory();

        var ground = SideTaskPolicy.Ground(new HarnessLayout(main.Path, main.Path), new HarnessConfig { AgentPolicy = Policy }, DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal(["NPM_TOKEN"], ground.Child.KeepEnvironment);
    }

    /// <summary>Where the configuration says nothing of an agent's children, and where a step has no ground, the defaults hold.</summary>
    [Fact]
    public void WhereNothingIsSaid_TheDefaultsHold()
    {
        using var main = new TempDirectory();

        Assert.Same(AgentChildSettings.Default, Step().Child);
        Assert.Empty(SideTaskPolicy.Ground(new HarnessLayout(main.Path, main.Path), new HarnessConfig(), DssHarness.Core.Agents.Isolation.HiddenGround.None).Child.KeepEnvironment);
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
