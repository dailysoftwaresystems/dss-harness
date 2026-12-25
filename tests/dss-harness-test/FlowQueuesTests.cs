using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The steps ready to start, kept by the queue each stands in (<see cref="FlowQueues{T}"/>): what a step wants is read of
/// its claims, and each queue's walkable steps are those its trees let start next, kept as steps come and go and as what
/// runs holds of a tree changes - never by looking through the steps that wait.
/// </summary>
public sealed class FlowQueuesTests
{
    /// <summary>The order the steps stand in.</summary>
    private static readonly IComparer<Waiting> InTurn = Comparer<Waiting>.Create((one, other) => one.Number.CompareTo(other.Number));

    /// <summary>
    /// A step's tree of its own is the one tree other than the main tree it claims, at the highest it claims of it, with what
    /// it claims of the main tree; one that claims two such trees has none, and every claim stands in its queue by its tree.
    /// </summary>
    [Fact]
    public void WhatAStepWants_IsReadOfItsClaims()
    {
        var reason = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Read), new("a1", FlowClaimKind.Write)], FlowUseKey.MaxReasoningAgents, null, alone: false);
        Assert.Equal("a1", reason.Tree);
        Assert.Equal(new FlowQueueKey("main:Read", new FlowTreeRoom(FlowClaimKind.Write, Counted: true, Main: FlowClaimKind.Read), FlowUseKey.MaxReasoningAgents, null, false), reason.Key);

        var push = FlowWant.Of([new("the remote", FlowClaimKind.Write)], null, null, alone: true);
        Assert.Equal("the remote", push.Tree);
        Assert.Equal(new FlowQueueKey(string.Empty, new FlowTreeRoom(FlowClaimKind.Write, Counted: false, Main: null), null, null, true), push.Key);

        var two = FlowWant.Of([new("a2", FlowClaimKind.Read), new("a1", FlowClaimKind.Write), new("a1", FlowClaimKind.Write)], null, null, alone: false);
        Assert.Null(two.Tree);
        Assert.Equal(new FlowQueueKey("a1:Write|a2:Read", null, null, null, false), two.Key);

        var build = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Run), new("a1", FlowClaimKind.Read), new("a1", FlowClaimKind.Run)], FlowUseKey.MaxParallelProcesses, null, alone: false);
        Assert.Equal(new FlowTreeRoom(FlowClaimKind.Run, Counted: true, Main: FlowClaimKind.Run), build.Key.Own);
    }

    /// <summary>
    /// However steps came, went and came again, and the levels of their trees moved, each queue's walkable steps and the
    /// first barred step for each claim of the main tree are those a store given the same steps at once finds: over 2,000 changes made by chance. Red where a tree's part is not given back before it is found again, or is
    /// not found again as a step goes or a level turns.
    /// </summary>
    [Fact]
    public void WhatAStoreFinds_IsWhatOneMadeAtOnceFinds_HoweverItsStepsCameAndWent()
    {
        var chance = new Random(41_207);
        var levels = new Dictionary<string, FlowTreeLevel>(StringComparer.Ordinal) { ["a1"] = FlowTreeLevel.Free, ["a2"] = FlowTreeLevel.Free };
        var store = new FlowQueues<Waiting>(InTurn, tree => levels.GetValueOrDefault(tree));
        var steps = Enumerable.Range(0, 40).Select(number => new Waiting(number)).ToList();
        var kept = new Dictionary<Waiting, FlowWant>(ReferenceEqualityComparer.Instance);

        for (var change = 0; change < 2_000; change++)
        {
            var step = steps[chance.Next(steps.Count)];

            switch (chance.Next(4))
            {
                case 0 or 1:
                    kept[step] = Made(chance);
                    store.Put(step, kept[step]);
                    break;
                case 2:
                    _ = kept.Remove(step);
                    store.Remove(step);
                    break;
                default:
                    var tree = chance.Next(2) == 0 ? "a1" : "a2";
                    levels[tree] = (FlowTreeLevel)chance.Next(4);
                    store.Turned(tree);
                    break;
            }

            var whole = new FlowQueues<Waiting>(InTurn, tree => levels.GetValueOrDefault(tree));

            foreach (var (each, want) in kept.OrderBy(entry => entry.Key.Number))
            {
                whole.Put(each, want);
            }

            Assert.Equal(Said(whole), Said(store));
        }
    }

    /// <summary>
    /// Steps put on one agent's tree and the tree's level turned as many times: each change costs the queues of that tree,
    /// never the steps that wait on it. Counted at three sizes, never by a clock, in operations: each operation of an ordered
    /// set (<see cref="Ranked{T}"/>) is one step, its ways down none (<see cref="DssHarness.Core.Work.Operation"/>) - so what
    /// is held exactly linear is the count of operations and looks, and a way down, which grows with the set's size as its
    /// logarithm, is no part of it.
    /// </summary>
    [Fact]
    public void StepsPutOnOneTree_AndItsLevelTurned_CostTheTreesQueues()
    {
        _ = LinearWork.Holds(
            size =>
            {
                var level = FlowTreeLevel.Free;
                var store = new FlowQueues<Waiting>(InTurn, _ => level);
                var reason = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Read), new("a1", FlowClaimKind.Write)], FlowUseKey.MaxReasoningAgents, null, alone: false);
                var build = FlowWant.Of([new("a1", FlowClaimKind.Run)], FlowUseKey.MaxParallelProcesses, null, alone: false);

                return () =>
                {
                    for (var number = 0; number < size; number++)
                    {
                        store.Put(new Waiting(number), number % 2 == 0 ? reason : build);
                        level = (FlowTreeLevel)(number % 4);
                        store.Turned("a1");
                    }

                    Assert.Equal(size, store.Count);
                };
            },
            200,
            operations: true);
    }

    /// <summary>A want made by chance: of a kind that claims an agent's tree beside the main tree or not, counted or not, alone or not.</summary>
    private static FlowWant Made(Random chance)
    {
        FlowClaimKind[] kinds = [FlowClaimKind.Read, FlowClaimKind.Run, FlowClaimKind.Write];
        var claims = new List<FlowClaim>();

        if (chance.Next(4) > 0)
        {
            claims.Add(new(chance.Next(2) == 0 ? "a1" : "a2", kinds[chance.Next(3)]));
        }

        if (chance.Next(2) == 0)
        {
            claims.Add(new(FlowClaims.Main, kinds[chance.Next(3)]));
        }

        var limit = chance.Next(3) switch
        {
            0 => (FlowUseKey?)FlowUseKey.MaxReasoningAgents,
            1 => FlowUseKey.MaxParallelProcesses,
            _ => null,
        };

        return FlowWant.Of(claims, limit, null, alone: chance.Next(8) == 0);
    }

    /// <summary>What a store holds, as a row says it: each queue's walkable steps and its steps, the steps that run alone, and the first barred step for each claim of the main tree.</summary>
    private static string Said(FlowQueues<Waiting> store)
        => string.Join(
            '\n',
            store.Queues
                .Select(queue => $"{queue.Key}: {string.Join(' ', Each(queue.Heads).Select(head => head.Number))} of {string.Join(' ', Each(queue.Steps).Select(step => step.Number))}")
                .Order(StringComparer.Ordinal)
                .Append($"alone {string.Join(' ', Each(store.Alone).Select(step => step.Number))}")
                .Append(string.Join(' ', Enum.GetValues<FlowClaimKind>().Select(kind => $"{kind}:{store.FirstKeep(kind)?.Number}"))));

    /// <summary>The entries of <paramref name="set"/>, in order.</summary>
    private static IEnumerable<Waiting> Each(Ranked<Waiting> set)
    {
        for (var at = set.First; at is not null; at = set.After(at))
        {
            yield return at;
        }
    }

    /// <summary>
    /// Each queue is numbered as the store first meets it, from 1, and keeps its number for as long as the store is driven,
    /// its steps gone and come again: what a step's record names the queue it waits in by. A session that takes the run up
    /// gives a queue the number its records named where no other queue has it, else one past every number they named - so a
    /// number is never given two queues. Red where a queue emptied is numbered anew, a named number is not taken up, or a
    /// new one is given below what the records named.
    /// </summary>
    [Fact]
    public void EachQueue_KeepsTheNumberItWasFirstGiven_AndASessionTakesUpWhatTheRecordsNamed()
    {
        var build = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Run)], FlowUseKey.MaxParallelProcesses, null, alone: false);
        var reason = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Read), new("a1", FlowClaimKind.Write)], FlowUseKey.MaxReasoningAgents, null, alone: false);
        var commit = FlowWant.Of([new(FlowClaims.Main, FlowClaimKind.Write)], null, null, alone: false);
        var (one, two, three) = (new Waiting(1), new Waiting(2), new Waiting(3));

        var store = new FlowQueues<Waiting>(InTurn, _ => FlowTreeLevel.Free);
        store.Put(one, build);
        store.Put(two, reason);
        store.Remove(one);
        store.Put(three, build);
        store.Put(one, commit);

        Assert.Equal<int?>([3, 2, 1], [store.NumberOf(one), store.NumberOf(two), store.NumberOf(three)]);

        var resumed = new FlowQueues<Waiting>(InTurn, _ => FlowTreeLevel.Free);
        resumed.NumberFrom(4);
        resumed.Put(two, reason, named: 2);
        resumed.Put(three, build, named: 2);
        resumed.Put(one, commit);

        Assert.Equal<int?>([6, 2, 5], [resumed.NumberOf(one), resumed.NumberOf(two), resumed.NumberOf(three)]);
        Assert.Null(resumed.NumberOf(new Waiting(4)));
    }

    /// <summary>A step ready to start.</summary>
    /// <param name="Number">Its place in the order.</param>
    private sealed record Waiting(int Number);
}
