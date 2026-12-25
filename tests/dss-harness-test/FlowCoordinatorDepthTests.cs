using DssHarness.Core.Orchestration.Flow;
using static DssHarness.Tests.DeepFlow;

namespace DssHarness.Tests;

/// <summary>
/// The coordinator's walks of what stands in a group, at any depth: each over groups the engine itself opened, one in another,
/// a step not started in the deepest and one not drawn beside each group, in a child on a small stack - where a walk that is a
/// call inside a call at each level ends the child (<see cref="SmallStack"/>).
/// </summary>
public sealed class FlowCoordinatorDepthTests
{
    /// <summary>Why a row ends a tree.</summary>
    private const string Because = "the row ends it";

    /// <summary>
    /// A tree of groups drawn and never begun is found so, and ended NotRun, each step of it once: 10, 1,000 and 100,000 deep,
    /// in work linear in the depth. Red where whether a group has begun anything is asked by a call at each level, or asked of
    /// all that is in it again at each (FlowCoordinator.BegunNothing, FlowCoordinator.NotRunUnbegun).
    /// </summary>
    [Fact]
    public async Task ATreeThatBeganNothing_IsNotRun_InWorkLinearInItsDepth_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(FlowCoordinatorDepthTests), nameof(ATreeNotRun), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ATreeThatBeganNothing_IsNotRun_InWorkLinearInItsDepth_OnASmallStack"/>.</summary>
    internal static string ATreeNotRun() => SmallStack.Run(() =>
    {
        LinearWork.HoldsAtAnySize(
            deep =>
            {
                var (coordinator, made) = Opened(deep);

                return () =>
                {
                    Assert.True(FlowCoordinator.BegunNothing(made[0]));
                    coordinator.NotRunUnbegun(made[0], FlowNotRunCause.LoopDecided, Because);

                    Assert.All(made, instance => Assert.Equal((FlowInstanceState.NotRun, FlowNotRunCause.LoopDecided, Because), (instance.State, instance.NotRunCause, instance.NotRunBecause)));

                    // The step beside a group stands in the group a level out: each in the tree drawn NotRun with it, and the
                    // first, beside the tree's own group at the top, left undrawn, for the tree ended is not the top.
                    Assert.All(
                        Enumerable.Range(2, deep - 1),
                        level =>
                        {
                            var beside = made[level - 2].OwnScope!.Members[Name("beside", level)];
                            Assert.Equal((FlowInstanceState.NotRun, FlowNotRunCause.LoopDecided, Because), (beside.State, beside.NotRunCause, beside.NotRunBecause));
                        });
                    Assert.DoesNotContain(Name("beside", 1), coordinator.Top.Instantiated);
                };
            },
            "a tree that began nothing not run",
            operations: true);

        return "held";
    });

    /// <summary>
    /// One step begun in the deepest of 100,000 groups is found, and an iteration of as many whose steps wait for the hold of a
    /// plan update is at rest. Red where either is asked by a call at each level (FlowCoordinator.BegunNothing,
    /// FlowCoordinator.IterationAtRest).
    /// </summary>
    [Fact]
    public async Task WhetherATreeIsAtRest_IsAskedAtAnyDepth_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(FlowCoordinatorDepthTests), nameof(ATreeAtRest), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="WhetherATreeIsAtRest_IsAskedAtAnyDepth_OnASmallStack"/>.</summary>
    internal static string ATreeAtRest() => SmallStack.Run(() =>
    {
        var (coordinator, made) = Opened(100_000);
        var top = made[0].DeclaredScope!;

        Assert.True(coordinator.IterationAtRest(top));
        Assert.True(FlowCoordinator.BegunNothing(made[0]));

        made[^1].State = FlowInstanceState.Running;

        Assert.False(coordinator.IterationAtRest(top));
        Assert.False(FlowCoordinator.BegunNothing(made[0]));
        return "held";
    });

    /// <summary>
    /// A visit a redirect leaves is skipped with all that is open in it, each group after what is in it, in work linear in the
    /// depth: 10, 1,000 and 100,000 groups. Red where what is open in a group is left by a call
    /// at each level (FlowCoordinator.Leaving), or where a visit left is spelt though it owes no redirect
    /// (FlowCoordinator.DropRedirectsOf), so each level spells every one above it.
    /// </summary>
    [Fact]
    public async Task AVisitLeft_IsSkippedWithAllInIt_AtAnyDepth_OnASmallStack()
        => Assert.Equal(new ChildRunAnswer(0, "held", ""), await ChildRun.MethodAsync(typeof(FlowCoordinatorDepthTests), nameof(AVisitLeft), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AVisitLeft_IsSkippedWithAllInIt_AtAnyDepth_OnASmallStack"/>.</summary>
    internal static string AVisitLeft() => SmallStack.Run(() =>
    {
        static Action Left(int deep)
        {
            var (coordinator, made) = Opened(deep);

            return () =>
            {
                coordinator.Leave(made[0], Because);

                Assert.All(made, instance => Assert.Equal(FlowInstanceState.Skipped, instance.State));
                Assert.All(made.SkipLast(1), instance => Assert.Equal(Because, instance.SkippedBecause));
                Assert.Equal($"withdrawn before it started: {Because}", made[^1].SkippedBecause);
                Assert.All(made.Zip(made.Skip(1)), pair => Assert.True(pair.First.EndedIn > pair.Second.EndedIn));
            };
        }

        LinearWork.HoldsAtAnySize(Left, "a visit left with all in it", operations: true);
        return "held";
    });

    /// <summary>
    /// A coordinator with <paramref name="depth"/> groups open, each in the one before it and opened by the engine as its
    /// schedule opens one, and the step in the deepest drawn and not started: the groups from the outermost in, then the step.
    /// </summary>
    /// <param name="depth">How many groups.</param>
    private static (FlowCoordinator Coordinator, IReadOnlyList<FlowInstance> Made) Opened(int depth)
    {
        var definition = TestAdvice.Named(Read(Nest(
            depth,
            (level, inner) => [Step(Name("beside", level), "orient"), Map(("name", Text(Name("g", level))), ("steps", inner))],
            Step("leaf", "orient"))));
        var coordinator = new FlowCoordinator(definition, new FlowPlanUpdateTests.FakeRunner(), new FlowPlanUpdateTests.RunnerFacts(), new JumpingClock(), advisor: TestAdvice.None);
        var made = new List<FlowInstance>(depth + 1);
        var scope = coordinator.Top;
        var steps = definition.Steps;

        while (steps[^1] is { IsGroup: true } group)
        {
            made.Add(coordinator.OpenGroup(scope, group));
            scope = made[^1].OwnScope!;
            steps = group.Steps;
        }

        made.Add(coordinator.Create(scope, steps[^1], FlowInstanceState.NotStarted));
        return (coordinator, made);
    }
}
