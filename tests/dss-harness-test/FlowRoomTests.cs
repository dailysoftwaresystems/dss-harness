using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The room there is to start steps (<see cref="FlowRoom"/>): a claim meets what is held of its tree exactly where any one
/// claim held beside it would, a claim given back leaves its tree held as much as the claims still on it take, each pool's
/// limit is taken apart from every other, a walk's room reads the run's kept one and leaves it as it was, and a step asked
/// costs what it claims, never what is held.
/// </summary>
public sealed class FlowRoomTests
{
    private static readonly FlowClaimKind[] Kinds = [FlowClaimKind.Read, FlowClaimKind.Run, FlowClaimKind.Write];

    /// <summary>
    /// Whatever is held of a tree - nothing, or any set of kinds, held in any order, by what runs or by what waits on a
    /// claim and keeps it - a claim of each kind meets it exactly where one claim held of it conflicts
    /// (<see cref="FlowClaim.Conflicts"/>), and a claim on another tree meets none of it: the highest level held says all
    /// that the claims on a tree keep out.
    /// </summary>
    [Fact]
    public void AClaim_MeetsWhatIsHeldOfItsTree_WhereAnyOneClaimHeldBesideItWould()
    {
        var met = new List<string>();

        for (var set = 0; set < 1 << Kinds.Length; set++)
        {
            var held = Kinds.Where((_, at) => (set & (1 << at)) != 0).Select(kind => new FlowClaim("a1", kind)).ToList();

            foreach (var order in new[] { held, Enumerable.Reverse(held).ToList() })
            {
                var room = new FlowRoom();

                foreach (var claim in order)
                {
                    room.Hold([claim]);
                }

                foreach (var kind in Kinds)
                {
                    var asked = new FlowClaim("a1", kind);
                    Assert.Equal(held.Any(asked.Conflicts), room.Meets([asked]));
                    Assert.False(room.Meets([new FlowClaim("a2", kind)]));

                    if (room.Meets([new FlowClaim("a2", FlowClaimKind.Write), asked]))
                    {
                        met.Add($"{string.Join("+", held.Select(claim => claim.Kind))} {kind}");
                    }
                }
            }
        }

        // Each set the claim meets, in both orders: a write meets anything held, a run what runs or writes, a read what writes.
        Assert.Equal(
            [
                "Read Write", "Read Write",
                "Run Run", "Run Write", "Run Run", "Run Write",
                "Read+Run Run", "Read+Run Write", "Read+Run Run", "Read+Run Write",
                "Write Read", "Write Run", "Write Write", "Write Read", "Write Run", "Write Write",
                "Read+Write Read", "Read+Write Run", "Read+Write Write", "Read+Write Read", "Read+Write Run", "Read+Write Write",
                "Run+Write Read", "Run+Write Run", "Run+Write Write", "Run+Write Read", "Run+Write Run", "Run+Write Write",
                "Read+Run+Write Read", "Read+Run+Write Run", "Read+Run+Write Write", "Read+Run+Write Read", "Read+Run+Write Run", "Read+Run+Write Write",
            ],
            met);
    }

    /// <summary>
    /// Whatever is held of a tree, and whichever of it is given back, in any order - a kind held twice and given back once
    /// among it - a claim of each kind meets what is left exactly where a room that held only what is left would: a write
    /// given back no longer keeps the readers out, and one given back of two still does.
    /// </summary>
    [Fact]
    public void AClaimGivenBack_LeavesItsTreeHeldAsMuchAsTheClaimsStillOnItTake()
    {
        var asked = 0;

        for (var set = 0; set < 1 << Kinds.Length; set++)
        {
            var held = Kinds.Where((_, at) => (set & (1 << at)) != 0).Select(kind => new FlowClaim("a1", kind)).ToList();

            for (var back = 0; back < 1 << held.Count; back++)
            {
                var given = held.Where((_, at) => (back & (1 << at)) != 0).ToList();
                var left = held.Where((_, at) => (back & (1 << at)) == 0).ToList();

                foreach (var twice in new[] { false, true })
                {
                    var room = new FlowRoom();
                    room.Hold(held);
                    room.Hold(twice ? given : []);
                    room.Hold(Enumerable.Reverse(given), by: -1);

                    var only = new FlowRoom();
                    only.Hold(twice ? held : left);

                    foreach (var kind in Kinds)
                    {
                        Assert.Equal(only.Meets([new FlowClaim("a1", kind)]), room.Meets([new FlowClaim("a1", kind)]));
                        asked++;
                    }
                }
            }
        }

        // Every set of the three kinds, each subset of it given back, once and with it held twice: 27 pairs, both ways.
        Assert.Equal(27 * 2 * Kinds.Length, asked);
    }

    /// <summary>
    /// A walk's room reads all the room the run keeps holds, takes and runs, beside its own, and what is held, taken or run in
    /// it never reaches the kept one: the next walk finds the kept room as it was, and what the kept room gives back after the
    /// walk began is gone from it too.
    /// </summary>
    [Fact]
    public void AWalksRoom_ReadsTheKeptOne_AndLeavesItAsItWas()
    {
        var kept = new FlowRoom();
        kept.Hold([new FlowClaim("a1", FlowClaimKind.Read)]);
        kept.Take(FlowUseKey.MaxParallelProcesses, null, 2);
        kept.Runs(alone: false);

        var walk = kept.Walk();
        walk.Hold([new FlowClaim("a2", FlowClaimKind.Write)]);
        walk.Take(FlowUseKey.MaxParallelProcesses, null, 1);
        walk.Runs(alone: true);

        Assert.Equal(
            (true, true, false, 3, 2, true),
            (walk.Meets([new FlowClaim("a1", FlowClaimKind.Write)]), walk.Meets([new FlowClaim("a2", FlowClaimKind.Read)]), walk.Meets([new FlowClaim("a1", FlowClaimKind.Run)]), walk.Taken(FlowUseKey.MaxParallelProcesses, null), walk.Running, walk.Alone));
        Assert.Equal(
            (true, false, 2, 1, false),
            (kept.Meets([new FlowClaim("a1", FlowClaimKind.Write)]), kept.Meets([new FlowClaim("a2", FlowClaimKind.Read)]), kept.Taken(FlowUseKey.MaxParallelProcesses, null), kept.Running, kept.Alone));

        // What the run gives back is gone from a walk over it at once.
        kept.Hold([new FlowClaim("a1", FlowClaimKind.Read)], by: -1);
        kept.Runs(alone: false, by: -1);
        kept.Take(FlowUseKey.MaxParallelProcesses, null, -2);
        Assert.Equal(
            (false, 1, 1),
            (walk.Meets([new FlowClaim("a1", FlowClaimKind.Write)]), walk.Taken(FlowUseKey.MaxParallelProcesses, null), walk.Running));

        var next = kept.Walk();
        Assert.Equal(
            (false, false, 0, 0, false),
            (next.Meets([new FlowClaim("a1", FlowClaimKind.Write)]), next.Meets([new FlowClaim("a2", FlowClaimKind.Write)]), next.Taken(FlowUseKey.MaxParallelProcesses, null), next.Running, next.Alone));
    }

    /// <summary>
    /// As many walks as the run's kept room holds claims, each over it and asking one step on a tree it holds, cost what they
    /// ask, each step counted (<see cref="LinearWork.Holds"/>): a walk's room is made in one step and reads what is kept one
    /// tree at a time, so one that copied what the run holds into each walk would take the square of the size.
    /// </summary>
    [Fact]
    public void AsManyWalksAsTheRunHoldsClaims_CostWhatTheyAsk_NeverWhatTheRunHolds()
        => _ = LinearWork.Holds(
            size =>
            {
                var kept = new FlowRoom();
                kept.Hold(Enumerable.Range(0, size).Select(at => new FlowClaim($"held{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", FlowClaimKind.Read)));

                for (var at = 0; at < size; at++)
                {
                    kept.Runs(alone: false);
                }

                return () =>
                {
                    for (var at = 0; at < size; at++)
                    {
                        var walk = kept.Walk();
                        Assert.True(walk.Meets([new FlowClaim($"held{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", FlowClaimKind.Write)]));
                        Assert.Equal(size, walk.Running);
                    }
                };
            },
            100);

    /// <summary>
    /// Each pool's limit is taken apart from every other: by the limit, and by the use whose limit it is, the run's own
    /// apart from every use's; and what runs is counted, one that runs alone said so.
    /// </summary>
    [Fact]
    public void EachPoolsLimit_IsTakenApart_AndWhatRunsIsCounted()
    {
        var tree = FlowScope.Of(WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n  - name: two\n    type: orient\n"));
        var (one, two) = (tree.Top[0], tree.Top[1]);
        var room = new FlowRoom();

        room.Take(FlowUseKey.MaxParallelProcesses, null, 3);
        room.Take(FlowUseKey.MaxParallelProcesses, one, 2);
        room.Take(FlowUseKey.MaxParallelProcesses, one, 1);
        room.Take(FlowUseKey.MaxReasoningAgents, one, 1);
        room.Runs(alone: false);

        Assert.Equal(
            [3, 3, 0, 1, 0, 0],
            new[]
            {
                room.Taken(FlowUseKey.MaxParallelProcesses, null),
                room.Taken(FlowUseKey.MaxParallelProcesses, one),
                room.Taken(FlowUseKey.MaxParallelProcesses, two),
                room.Taken(FlowUseKey.MaxReasoningAgents, one),
                room.Taken(FlowUseKey.MaxReasoningAgents, null),
                room.Taken(FlowUseKey.MaxOpenAgents, one),
            });
        Assert.Equal((1, false), (room.Running, room.Alone));

        room.Runs(alone: true);
        room.Runs(alone: false);
        Assert.Equal((3, true), (room.Running, room.Alone));
    }

    /// <summary>
    /// A walk that asks as many steps as there are claims held, each on a tree of its own, costs what it holds and asks,
    /// each step counted (<see cref="LinearWork.Holds"/>), never a clock: a room that looked through what is held for each
    /// claim asked would take the square of the size.
    /// </summary>
    [Fact]
    public void ARoomAskedOfAsManyStepsAsItHolds_CostsWhatItHoldsAndAsks()
        => _ = LinearWork.Holds(
            size =>
            {
                var held = Enumerable.Range(0, size).Select(at => new FlowClaim($"held{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", FlowClaimKind.Read)).ToList();
                var asked = Enumerable.Range(0, size).Select(at => new FlowClaim($"asked{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}", FlowClaimKind.Write)).ToList();

                return () =>
                {
                    var room = new FlowRoom();
                    room.Hold(held);

                    foreach (var claim in asked)
                    {
                        Assert.False(room.Meets([claim]));
                        room.Take(FlowUseKey.MaxOpenAgents, null, 1);
                    }

                    Assert.Equal(size, room.Taken(FlowUseKey.MaxOpenAgents, null));
                };
            },
            100);
}
