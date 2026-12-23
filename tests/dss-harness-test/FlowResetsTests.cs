using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What a redirect sends the run back over (<see cref="FlowResets"/>): the step it names and every step of its scope that
/// depends on it, collected depth first in the order they are declared, in work linear in the scope.
/// </summary>
public sealed class FlowResetsTests
{
    private static WorkflowStep Step(string name, params string[] dependsOn) => new() { Name = name, DependsOn = dependsOn };

    /// <summary>What a redirect to <paramref name="target"/> resets of <paramref name="declared"/>, asked as the engine asks it: of the scope's dependents, read once (FlowCoordinator.ResetBy).</summary>
    private static IReadOnlyList<WorkflowStep> ResetsOf(IReadOnlyList<WorkflowStep> declared, WorkflowStep target, bool alwaysAround)
        => FlowResets.Of(FlowResets.Dependents(declared, static step => step), target, alwaysAround);

    /// <summary>
    /// The steps are collected the target first, then each step that depends on one collected with all that depends on it,
    /// before the next: one that two of them lead to is collected once, where the first leads to it. A handler and an always
    /// step are passed by, with what only they lead to, and a scope inside an always group gives none - asked of the entry
    /// the engine asks (ResetsOf). Red where the last declared is collected first, or a handler, an always step or a step
    /// of a scope inside an always group is collected (FlowResets.IsReset, the one rule of it).
    /// </summary>
    [Fact]
    public void WhatARedirectResets_IsCollectedDepthFirst_InTheOrderDeclared()
    {
        IReadOnlyList<WorkflowStep> declared =
        [
            Step("before"),
            Step("target", "before"),
            Step("left", "target"),
            Step("right", "target"),
            Step("both", "right", "left", "left"),
            Step("beside"),
            Step("mend", "target") with { On = new FlowOn("target", "failure", []) },
            Step("after-mend", "mend"),
            Step("tidy", "target") with { Always = true },
            Step("after-right", "right"),
        ];

        Assert.Equal(
            ["target", "left", "both", "right", "after-right"],
            ResetsOf(declared, declared[1], alwaysAround: false).Select(step => step.Name));
        Assert.Empty(ResetsOf(declared, declared[1], alwaysAround: true));
        Assert.Empty(ResetsOf(declared, declared[6], alwaysAround: false));
    }

    /// <summary>
    /// A redirect to the first of a chain of steps resets them all in work linear in the chain, at any length: 10, 1,000 and
    /// 100,000 steps, each depending on the one before it. Red where the scope's steps are gone through for each step
    /// collected (FlowResets.Of).
    /// </summary>
    [Fact]
    public void WhatARedirectResetsOfAChain_IsCollected_InWorkLinearInTheChain()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                WorkflowStep[] chain = [.. Enumerable.Range(1, size).Select(at => at == 1 ? Step(DeepFlow.Name("s", at)) : Step(DeepFlow.Name("s", at), DeepFlow.Name("s", at - 1)))];

                // Each read of the scope's steps counted, however it looks through them.
                var declared = Core.Work.Looked(chain);

                return () => Assert.Equal(chain, ResetsOf(declared, chain[0], alwaysAround: false), ReferenceEqualityComparer.Instance);
            },
            "what a redirect resets of a chain");

    /// <summary>
    /// What a redirect to each step of a scope resets, found for them all at once (<see cref="FlowScopeResets"/>), is what
    /// one redirect to it resets: the same steps, each held by its number, weighed together as one each, and what a reset of
    /// each resets next are the steps that depend on it - with none of them a handler or an always step, and none at all
    /// inside an always group. Red where either reads the scope by another rule than the other.
    /// </summary>
    /// <param name="alwaysAround">Whether a group around the scope says <c>always</c>.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatEachRedirectOfAScopeResets_FoundForAllAtOnce_IsWhatOneResets(bool alwaysAround)
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            """
            name: flow
            steps:
              - {name: before, type: orient}
              - {name: target, type: orient, dependsOn: [before]}
              - {name: left, type: orient, dependsOn: [target]}
              - {name: right, type: orient, dependsOn: [target]}
              - {name: both, type: orient, dependsOn: [right, left]}
              - {name: beside, type: orient}
              - {name: mend, type: orient, dependsOn: [target], on: {step: target, outcome: failure}}
              - {name: after-mend, type: orient, dependsOn: [mend]}
              - {name: tidy, type: orient, dependsOn: [target], always: true}
              - {name: after-right, type: orient, dependsOn: [right]}
            """);
        var members = FlowScope.Of(definition).Top;
        var resets = new FlowScopeResets(members, alwaysAround);
        var ones = new ReachedWeights(resets.Count);

        foreach (var member in members.Where(member => resets.NumberOf(member) != 0))
        {
            ones.Give(resets.NumberOf(member), 1);
        }

        Assert.All(members, target =>
        {
            var one = ResetsOf(definition.Steps, target.Step, alwaysAround);
            var all = resets.Of(target);

            Assert.Equal(
                one.Select(step => step.Name).Order(StringComparer.Ordinal),
                members.Where(member => all.Holds(resets.NumberOf(member))).Select(member => member.Name).Order(StringComparer.Ordinal));
            Assert.Equal(one.Count, (int)ones.Of(all));
        });
        Assert.Equal(alwaysAround ? [] : ["left", "right"], resets.Next(members[1]).Select(member => member.Name));
    }
}
