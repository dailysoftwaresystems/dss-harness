using DssHarness.Core.Orchestration.Flow;
using static DssHarness.Tests.DeepFlow;

namespace DssHarness.Tests;

/// <summary>What a resume compares of a definition, at any depth, in a child on a small stack - where a walk that is a call inside a call at each level ends the child (<see cref="SmallStack"/>).</summary>
public sealed class FlowResumeDepthTests
{
    /// <summary>
    /// What a definition says is made with each use's fingerprint left out, in work linear in its depth: 10, 1,000 and 100,000
    /// groups, each in the one before it and each with a use beside the next, say the same where every fingerprint is an
    /// earlier build's, and another where one step of the deepest is. Red where each level's steps are compared by a call in
    /// the level above's, or a use below the first level keeps its fingerprint (FlowResume.Said).
    /// </summary>
    [Fact]
    public async Task WhatADefinitionSays_LeavesEachUsesFingerprintOut_InWorkLinearInItsDepth_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(FlowResumeDepthTests), nameof(Said), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="WhatADefinitionSays_LeavesEachUsesFingerprintOut_InWorkLinearInItsDepth_OnASmallStack"/>.</summary>
    internal static string Said() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            size =>
            {
                var entry = Entry(size, "a");
                var frozen = FrozenSteps.Of(entry);
                var earlier = (frozen with
                {
                    Steps =
                    [
                        .. frozen.Steps.Select(each => each with { Step = each.Step.Use is { } use ? each.Step with { Use = use with { Fingerprint = "an earlier build's" } } : each.Step }),
                    ],
                }).Whole();
                var changed = Entry(size, "b");

                Assert.NotEqual(FlowRunContext.DigestOf(entry), FlowRunContext.DigestOf(earlier));

                return () =>
                {
                    var said = FlowResume.Said(entry);

                    Assert.Equal(said, FlowResume.Said(earlier));
                    Assert.NotEqual(said, FlowResume.Said(changed));
                };
            },
            "what a definition says of uses at every depth");

        return "held";
    });

    /// <summary>A flow of <paramref name="depth"/> groups, each with a use beside the next, the step <paramref name="deepest"/> in the last.</summary>
    private static WorkflowDefinition Entry(int depth, string deepest)
    {
        var (definition, problems) = WorkflowResolver.Resolve(
            Advised(Nest(
                depth,
                (level, below) => [Map(("name", Text(Name("part", level))), ("use", Text("./w/w.yml"))), Map(("name", Text(Name("group", level))), ("steps", below))],
                Step(deepest, "orient"))),
            "flow",
            path => path == "flow/w/w.yml" ? "name: w\nsteps:\n  - name: does\n    type: orient\n" : null);

        Assert.Empty(problems);
        return definition;
    }
}
