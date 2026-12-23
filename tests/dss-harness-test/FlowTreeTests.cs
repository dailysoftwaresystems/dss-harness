using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What may start next of the steps that claim one agent's tree (<see cref="FlowTree"/>), read of the first steps of its
/// queues alone and held to a walk that asks every step in turn; how much of a tree is held in all; and what each type of
/// step claims of the main tree beside an agent's.
/// </summary>
public sealed class FlowTreeTests
{
    /// <summary>The order the steps stand in.</summary>
    private static readonly IComparer<Waiting> InTurn = Comparer<Waiting>.Create((one, other) => one.Number.CompareTo(other.Number));

    /// <summary>Each kind of step that claims an agent's tree, with what it claims of the main tree beside it.</summary>
    private static readonly FlowTreeRoom[] Kinds =
    [
        new(FlowClaimKind.Read, Counted: false, Main: FlowClaimKind.Read),
        new(FlowClaimKind.Run, Counted: true, Main: null),
        new(FlowClaimKind.Write, Counted: true, Main: null),
        new(FlowClaimKind.Write, Counted: false, Main: null),
        new(FlowClaimKind.Write, Counted: false, Main: FlowClaimKind.Write),
        new(FlowClaimKind.Write, Counted: true, Main: FlowClaimKind.Read),
    ];

    /// <summary>
    /// Two claims on one tree stand together where neither writes it and not both run on it: a reader beside readers and
    /// beside a runner, a runner beside readers, and a writer beside nothing.
    /// </summary>
    [Theory]
    [InlineData(FlowClaimKind.Read, FlowClaimKind.Read, false)]
    [InlineData(FlowClaimKind.Read, FlowClaimKind.Run, false)]
    [InlineData(FlowClaimKind.Read, FlowClaimKind.Write, true)]
    [InlineData(FlowClaimKind.Run, FlowClaimKind.Read, false)]
    [InlineData(FlowClaimKind.Run, FlowClaimKind.Run, true)]
    [InlineData(FlowClaimKind.Run, FlowClaimKind.Write, true)]
    [InlineData(FlowClaimKind.Write, FlowClaimKind.Read, true)]
    [InlineData(FlowClaimKind.Write, FlowClaimKind.Run, true)]
    [InlineData(FlowClaimKind.Write, FlowClaimKind.Write, true)]
    public void TwoClaims_MeetOnOneTree_AndNeverOnTwo(FlowClaimKind one, FlowClaimKind other, bool meet)
    {
        Assert.Equal(meet, new FlowClaim("a1", one).Conflicts(new("a1", other)));
        Assert.False(new FlowClaim("a1", one).Conflicts(new("a2", other)));
    }

    /// <summary>
    /// A claim meets what is held of its tree in all, by the highest of it, just where it meets any claim that holds some:
    /// every set of claims on one tree, and every claim asked beside it.
    /// </summary>
    [Fact]
    public void AClaim_MeetsTheHighestOfWhatIsHeld_WhereItMeetsAnyOfIt()
    {
        FlowClaimKind[] kinds = [FlowClaimKind.Read, FlowClaimKind.Run, FlowClaimKind.Write];

        for (var set = 0; set < 1 << kinds.Length; set++)
        {
            FlowClaimKind[] held = [.. kinds.Where((_, at) => (set & (1 << at)) != 0)];
            var level = held.Select(FlowClaims.LevelOf).DefaultIfEmpty(FlowTreeLevel.Free).Max();

            Assert.All(kinds, kind => Assert.Equal(held.Any(other => new FlowClaim("a1", kind).Conflicts(new("a1", other))), FlowClaims.Meets(kind, level)));
        }
    }

    /// <summary>
    /// Walking a tree by its heads starts the steps a walk that asks every ready step in turn starts, in the same order:
    /// over 20,000 sets of steps made by chance, of every kind that claims an agent's tree, among steps that read, run on and
    /// write the main tree alone, the limits as full and both trees as held as chance has them. Red where a step that met a
    /// full limit keeps the tree, where one that met a claim does not, where the ones before the step that started are asked
    /// of again, where a head does not name the last step that keeps the tree from it, and where a step the tree bars does
    /// not keep the main tree from the steps after it.
    /// </summary>
    [Fact]
    public void AWalkByTheHeadsOfATree_StartsWhatAWalkOfEveryStepStarts()
    {
        var chance = new Random(98_013);
        var starts = 0;

        for (var run = 0; run < 20_000; run++)
        {
            var own = (FlowTreeLevel)chance.Next(4);
            var main = (FlowTreeLevel)chance.Next(4);
            int[] left = [.. Enumerable.Range(0, 4).Select(_ => chance.Next(3))];
            Waiting[] steps = [.. Enumerable.Range(0, chance.Next(1, 13)).Select(number => Made(chance, number))];

            var plain = WalkedStepByStep(steps, own, main, [.. left]);

            Assert.Equal(plain, WalkedByHeads(steps, own, main, [.. left]));
            starts += plain.Count;
        }

        Assert.True(starts > 5_000, $"the walks started {starts} steps");
    }

    /// <summary>
    /// What may start next on one tree, as its rule says it: on a free tree every step up to the first that writes it and
    /// counts against no limit, and behind a reader none that writes it, nor any behind the first that does - the one of a
    /// queue whose first stands before the reader too; on one read or run on, every step before the first that writes it, a
    /// second runner never; on one that is written, none. Red where a step that runs on the tree passes one that waits to
    /// write it behind a reader.
    /// </summary>
    /// <param name="held">How much of the tree is held.</param>
    /// <param name="steps">The steps ready on it, in order, a word each: <c>read</c>, <c>run</c>, <c>form</c> (writes it, counted), <c>rebase</c> (writes it), <c>reason</c> (writes it, counted, and reads the main tree).</param>
    /// <param name="heads">The places, from 0, of those that may start, each with the place of the last one that keeps the tree from it.</param>
    [Theory]
    [InlineData("Free", "form read run", "0 1 2")]
    [InlineData("Free", "read form run", "0")]
    [InlineData("Free", "read run form read", "0 1")]
    [InlineData("Free", "form read form run", "0 1")]
    [InlineData("Free", "read reason run", "0")]
    [InlineData("Free", "run rebase read", "0 1")]
    [InlineData("Free", "reason run reason rebase", "0 1<0 3<2")]
    [InlineData("Read", "run read rebase read", "0 1")]
    [InlineData("Read", "reason run read", "")]
    [InlineData("Run", "run read form", "1")]
    [InlineData("Write", "read run", "")]
    public void WhatMayStartNextOnATree_IsWhatNoEarlierStepKeepsItFrom(string held, string steps, string heads)
    {
        string[] words = steps.Split(' ');
        Waiting[] ready = [.. words.Select((word, number) => new Waiting(number, Array.IndexOf(["read", "run", "form", "rebase", "fold", "reason"], word), word == "reason" ? 2 : 0))];
        var (queues, keeping) = QueuesOf(ready);

        Assert.Equal(heads, string.Join(' ', FlowTree.HeadsOf(Enum.Parse<FlowTreeLevel>(held), queues, [keeping], InTurn).Heads
            .Select(head => head.Behind is { } behind ? $"{head.Step.Number}<{behind.Number}" : $"{head.Step.Number}")));
    }

    /// <summary>
    /// On a tree held at all, no step that may start stands behind one that keeps the tree by the main tree: the first step of
    /// each queue that writes it keeps it from every step after it, counted or not. A walk finds a tree again only where it
    /// holds it - it raised it, or started a step on it - so nothing such a find lets start is passed over
    /// for the main tree written, and the walk asks no such question of it. Over 20,000 sets of steps made by chance, of every
    /// kind that claims an agent's tree, each tree held as chance has it, from a place in the walk or its start. Red where a
    /// step that writes the tree and counts against a limit bars nothing behind it on a tree held.
    /// </summary>
    [Fact]
    public void ATreeHeldAtAll_LetsNoStepStartBehindOneThatKeepsItByTheMainTree()
    {
        var chance = new Random(41_207);

        for (var run = 0; run < 20_000; run++)
        {
            var held = (FlowTreeLevel)(1 + chance.Next(3));
            Waiting[] steps = [.. Enumerable.Range(0, chance.Next(1, 13)).Select(number => Made(chance, number)).Where(step => step.Own is not null)];
            var (queues, keeping) = QueuesOf(steps);
            var from = steps.Length == 0 || chance.Next(3) == 0 ? null : steps[chance.Next(steps.Length)];

            foreach (var head in FlowTree.HeadsOf(held, queues, [keeping], InTurn, from).Heads)
            {
                Must.Hold(head.Behind is null, $"on a tree held at {held}, step {head.Step.Number} of {string.Join(' ', steps.Select(step => step.Kind))} stands behind {head.Behind?.Number}");
            }
        }
    }

    /// <summary>
    /// A step the tree bars waits on a claim of it, and keeps what it claims of the main tree from the steps after it, of
    /// every tree: the first such step for each claim of the main tree is said - one of a queue that meets what is held, one
    /// behind the step that keeps the tree from every one after it, one that writes it behind the first that reads it - and
    /// never a step that may start, nor the next of a queue behind its first, which has its turn as that one starts. Red where
    /// a barred step's claim of the main tree is not said, or where a step merely behind its queue's first is.
    /// </summary>
    /// <param name="held">How much of the tree is held.</param>
    /// <param name="steps">The steps ready on it, in order, a word each: <c>read</c> (reads it and the main tree), <c>run</c>, <c>form</c>, <c>rebase</c>, <c>fold</c> (writes it and the main tree), <c>reason</c> (writes it, counted, and reads the main tree).</param>
    /// <param name="keeps">The places, from 0, of the first barred step for each claim of the main tree, each with the claim.</param>
    [Theory]
    [InlineData("Write", "reason fold", "0:Read 1:Write")]
    [InlineData("Free", "fold reason read", "1:Read")]
    [InlineData("Free", "read fold", "1:Write")]
    [InlineData("Run", "reason run read", "0:Read")]
    [InlineData("Free", "reason run reason", "")]
    [InlineData("Free", "read read fold", "2:Write")]
    [InlineData("Read", "run fold reason", "1:Write 2:Read")]
    public void AStepTheTreeBars_KeepsTheMainTreeFromThere(string held, string steps, string keeps)
    {
        string[] words = steps.Split(' ');
        Waiting[] ready = [.. words.Select((word, number) => new Waiting(number, Array.IndexOf(["read", "run", "form", "rebase", "fold", "reason"], word), word == "reason" ? 2 : 0))];
        var (queues, keeping) = QueuesOf(ready);

        Assert.Equal(keeps, string.Join(' ', FlowTree.HeadsOf(Enum.Parse<FlowTreeLevel>(held), queues, [keeping], InTurn).Keeps
            .Select(kept => $"{kept.Step.Number}:{kept.Main}")));
    }

    /// <summary>
    /// What may start next on a tree is found by its queues, never by its steps: where a hundred times as many steps wait
    /// for one agent in the same queues - readers that count against no limit among them, behind which the next that writes
    /// is found - finding it takes no more than three times the steps, over a thousand places of the walk. Red where a tree's
    /// steps are looked through for those that may start.
    /// </summary>
    [Fact]
    public void TheHeadsOfATree_AreFoundByItsQueues_NeverByItsSteps()
    {
        var few = Steps(1_000);

        Assert.InRange(Steps(100_000), few, 3 * few);

        static long Steps(int size)
        {
            int[] kinds = [5, 1, 2, 0];
            Waiting[] ready = [.. Enumerable.Range(0, size).Select(number => new Waiting(number, kinds[number % kinds.Length], number % kinds.Length == 0 ? 2 : 0))];
            var (queues, keeping) = QueuesOf(ready);

            return Work.Counted(() =>
            {
                for (var ask = 0; ask < 1_000; ask++)
                {
                    Assert.NotEmpty(FlowTree.HeadsOf(FlowTreeLevel.Free, queues, [keeping], InTurn, from: ready[(int)((long)ask * (size - 10) / 1_000)]).Heads);
                }
            });
        }
    }

    /// <summary>
    /// Finding what may start next on a tree takes, of each queue, three operations at most - its first; where it writes the
    /// tree, the first step behind the first that reads it; and, where it claims the main tree, the first step the tree bars -
    /// and one more for each step that may start and each set of those that keep the tree by the main tree: so a queue that
    /// writes the tree behind a reader is asked for the step behind that reader once, though what it starts and what it bars
    /// both read it. Red where that step is asked for twice.
    /// </summary>
    [Fact]
    public void FindingWhatMayStartOnATree_AsksEachQueueThriceAtMost()
    {
        Waiting[] ready = [new(0, 0, 0), new(1, 4, 0), new(2, 0, 0), new(3, 4, 0)];
        var (queues, keeping) = QueuesOf(ready);
        FlowTreeHeads<Waiting>? found = null;

        // The readers' queue: its first and the first the tree bars; the writers': its first, the one behind the first reader,
        // and the first the tree bars; the one step that may start, against the one set that keeps the tree.
        Assert.Equal(6, Work.Counted(() => found = FlowTree.HeadsOf(FlowTreeLevel.Free, queues, [keeping], InTurn), operations: true));
        Assert.Equal([0], found!.Heads.Select(head => head.Step.Number));
        Assert.Equal("1:Write 2:Read", string.Join(' ', found.Keeps.Select(kept => $"{kept.Step.Number}:{kept.Main}")));
    }

    /// <summary>
    /// What the rule of a tree stands on, held of every type of step there is, however a step of it is written: one that
    /// counts against a limit and claims an agent's tree claims one such tree, and of the main tree nothing - or, where it
    /// writes the agent's, a read. So where the main tree is not being written, such a step waits on its limit alone or
    /// starts, and where it is, one that reads it keeps the agent's tree.
    /// </summary>
    [Fact]
    public void AStepThatCountsAndClaimsAnAgentsTree_ClaimsNoMoreOfTheMainTreeThanARead()
    {
        var both = new HashSet<string>();

        foreach (var type in WorkflowStepTypes.All.Where(type => type.CountsAgainst is "maxReasoningAgents" or "maxParallelProcesses" or "an open-agent slot"))
        {
            foreach (var step in Written(type.Type))
            {
                foreach (var writes in new[] { false, true })
                {
                    var claims = FlowClaims.Of(step, new Facts(writes), "a1");
                    var main = claims.Where(claim => claim.Tree == FlowClaims.Main).Select(claim => claim.Kind).ToList();
                    var own = claims.Where(claim => claim.Tree != FlowClaims.Main).ToList();

                    if (own.Count == 0)
                    {
                        continue;
                    }

                    both.Add(type.Type);
                    Assert.Equal("a1", Assert.Single(own).Tree);
                    Assert.True(main.Count == 0 || (main is [FlowClaimKind.Read] && own[0].Kind == FlowClaimKind.Write), $"{step}: {string.Join(", ", claims)}");
                }
            }
        }

        Assert.Equal(["build", "check-mutations", "reason", "run", "shard-form", "test"], both.Order(StringComparer.Ordinal));
    }

    /// <summary>A step of <paramref name="type"/> written each way that changes what it claims.</summary>
    private static IEnumerable<WorkflowStep> Written(string type)
        => from named in new[] { "none", "in", "of", "others" }
           from based in new[] { null, "item" }
           from access in new[] { null, "write" }
           select new WorkflowStep
           {
               Name = "step",
               Type = type,
               Runner = type == "run" ? "tool" : null,
               In = named == "in" ? "make" : null,
               Of = named == "of" ? "make" : null,
               Others = named == "others" ? "make" : null,
               Base = based,
               Access = access,
           };

    /// <summary>A step made by chance: of a kind that claims the agent's tree, or - one in four - of one that claims the main tree alone.</summary>
    private static Waiting Made(Random chance, int number)
    {
        if (chance.Next(4) == 0)
        {
            return new(number, -1 - chance.Next(3), 0);
        }

        var kind = chance.Next(Kinds.Length);

        // The limits are the reasoning agents of the run and of one use, and its processes and that use's.
        return new(number, kind, kind == 5 ? 2 + chance.Next(2) : chance.Next(2));
    }

    /// <summary>The steps a walk that asks each step in turn starts.</summary>
    private static List<int> WalkedStepByStep(Waiting[] steps, FlowTreeLevel own, FlowTreeLevel main, int[] left)
    {
        var started = new List<int>();

        foreach (var step in steps)
        {
            var meets = (step.Own is { } ofOwn && FlowClaims.Meets(ofOwn, own)) || (step.Main is { } ofMain && FlowClaims.Meets(ofMain, main));

            if (!meets && step.Counted && left[step.Limit] == 0)
            {
                continue;
            }

            own = Raised(own, step.Own);
            main = Raised(main, step.Main);

            if (meets)
            {
                continue;
            }

            if (step.Counted)
            {
                left[step.Limit]--;
            }

            started.Add(step.Number);
        }

        return started;
    }

    /// <summary>
    /// The steps a walk starts that asks, of those that claim the agent's tree, its heads alone, a queue no more once one of
    /// its steps waited, and that holds the main tree at what the first step the tree bars claims of it, for each claim.
    /// </summary>
    private static List<int> WalkedByHeads(Waiting[] steps, FlowTreeLevel own, FlowTreeLevel main, int[] left)
    {
        var started = new List<int>();
        var (queues, keeping) = QueuesOf(steps.Where(step => step.Own is not null));
        var closed = new HashSet<FlowTreeQueue<Waiting>>();
        var tree = FlowTree.HeadsOf(own, queues, [keeping], InTurn);

        // Where the main tree came to be written: before every step, or at one.
        var written = main == FlowTreeLevel.Write ? -1 : int.MaxValue;
        var at = -1;

        while (true)
        {
            var head = tree.Heads.FirstOrDefault(head => head.Step.Number > at && !closed.Contains(head.Queue) && (head.Behind is null || head.Behind.Number <= written));
            var beside = steps.FirstOrDefault(step => step.Number > at && step.Own is null);
            var keep = tree.Keeps.FirstOrDefault(kept => kept.Step.Number > at);

            if (keep.Step is { } barred
                && (head.Step is null || barred.Number < head.Step.Number)
                && (beside is null || barred.Number < beside.Number))
            {
                at = barred.Number;
                main = Raised(main, keep.Main);
                written = main == FlowTreeLevel.Write ? Math.Min(written, at) : written;
                continue;
            }

            if (head.Step is null && beside is null)
            {
                return started;
            }

            var step = beside is null || (head.Step is { } first && first.Number < beside.Number) ? head.Step! : beside;
            at = step.Number;

            var meets = step.Main is { } ofMain && FlowClaims.Meets(ofMain, main);
            var full = !meets && step.Counted && left[step.Limit] == 0;

            if (!full)
            {
                main = Raised(main, step.Main);
                written = main == FlowTreeLevel.Write ? Math.Min(written, at) : written;
            }

            if (meets || full)
            {
                if (ReferenceEquals(step, head.Step))
                {
                    closed.Add(head.Queue);
                }

                continue;
            }

            if (step.Counted)
            {
                left[step.Limit]--;
            }

            started.Add(at);

            if (step.Own is not null)
            {
                own = Raised(own, step.Own);
                tree = FlowTree.HeadsOf(own, queues, [keeping], InTurn, from: step);
            }
        }
    }

    /// <summary>The queues of <paramref name="steps"/> on their tree, and those of them that keep it by the main tree.</summary>
    private static (IReadOnlyList<FlowTreeQueue<Waiting>> Queues, Ranked<Waiting> Keeping) QueuesOf(IEnumerable<Waiting> steps)
    {
        var queues = new Dictionary<(int Kind, int Limit), FlowTreeQueue<Waiting>>();
        var keeping = new Ranked<Waiting>(InTurn);

        foreach (var step in steps)
        {
            if (!queues.TryGetValue((step.Kind, step.Limit), out var queue))
            {
                queues[(step.Kind, step.Limit)] = queue = new(Kinds[step.Kind], InTurn);
            }

            queue.Ready.Add(step);

            if (queue.Room.KeepsByTheMainTree)
            {
                keeping.Add(step);
            }
        }

        return ([.. queues.Values], keeping);
    }

    /// <summary>What is held of a tree once <paramref name="claim"/> stands beside what was.</summary>
    private static FlowTreeLevel Raised(FlowTreeLevel held, FlowClaimKind? claim)
        => claim is { } kind && FlowClaims.LevelOf(kind) is var level && level > held ? level : held;

    /// <summary>One step ready to start.</summary>
    /// <param name="Number">Its place in the order.</param>
    /// <param name="Kind">Which of <see cref="Kinds"/> it is of; below 0 for one that claims the main tree alone: reads it, runs on it, or writes it.</param>
    /// <param name="Limit">The limit it counts against, where it counts against one.</param>
    private sealed record Waiting(int Number, int Kind, int Limit)
    {
        /// <summary>What it claims of the agent's tree; null where nothing.</summary>
        public FlowClaimKind? Own => Kind < 0 ? null : Kinds[Kind].Claim;

        /// <summary>What it claims of the main tree; null where nothing.</summary>
        public FlowClaimKind? Main => Kind switch
        {
            -1 => FlowClaimKind.Read,
            -2 => FlowClaimKind.Run,
            < 0 => FlowClaimKind.Write,
            _ => Kinds[Kind].Main,
        };

        /// <summary>Whether it counts against a limit: a runner of the main tree does too.</summary>
        public bool Counted => Kind < 0 ? Kind == -2 : Kinds[Kind].Counted;
    }

    /// <summary>Runners that all write the tree they work in, or none.</summary>
    private sealed class Facts(bool writes) : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => writes;
    }
}
