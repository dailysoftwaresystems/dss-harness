using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What may still come, held to the caps on the run's instances (<see cref="FlowInstanceCaps"/>): how much of it counts
/// against each cap, and so how many more instances there may be at most.
/// </summary>
/// <remarks>
/// The parts everything that may come is made of (<see cref="PartsOf"/>) are gone through the other way round than as they are
/// weighed: from what comes to what each of it makes, each place taking how many of it there may be from all that make it, and
/// counting them against the cap that governs it. So one walk answers every cap, however many uses declare one of their own,
/// in work linear in the definition. Asked only where a number holds all that may come (<see cref="Unbounded"/>).
/// </remarks>
internal sealed partial class FlowComing
{
    /// <summary>
    /// How many more instances there may be at most where the run holds <paramref name="held"/>: of what may come, what each cap
    /// governs to the room the cap leaves; and the caps that leave less room than may come, in their order.
    /// </summary>
    /// <param name="caps">The caps of the run's definition.</param>
    /// <param name="held">The instances there are already, and those an ending owes, counted against them.</param>
    public (long Most, IReadOnlyList<FlowInstanceCaps.Cap> Met) Within(FlowInstanceCaps caps, FlowInstanceCaps.Count held)
    {
        ArgumentNullException.ThrowIfNull(caps);
        ArgumentNullException.ThrowIfNull(held);

        var coming = Against(caps);
        var met = new List<FlowInstanceCaps.Cap>();
        var most = 0L;

        foreach (var cap in Work.Each(caps.All))
        {
            var room = held.Room(cap);

            if (coming[cap.Order] > room)
            {
                met.Add(cap);
            }

            most = Add(most, Math.Min(coming[cap.Order], room));
        }

        return (most, met);
    }

    /// <summary>How many of the instances that may come count against each cap, by the cap's place among them.</summary>
    private long[] Against(FlowInstanceCaps caps)
    {
        var against = new long[caps.All.Count];
        var parts = new Dictionary<(Made Made, FlowScope.Placed Place), List<(Made Made, FlowScope.Placed Place, long Times)>>();
        var order = new List<(Made Made, FlowScope.Placed Place)>();

        // Each thing after all it is made of: nothing here comes to itself again, which no number would hold.
        var walk = new Memo<(Made Made, FlowScope.Placed Place), bool>(
            key => (parts[key] = PartsOf(key)).Select(part => (part.Made, part.Place)),
            (key, _) =>
            {
                order.Add(key);
                return true;
            },
            static _ => true);
        var times = new Dictionary<(Made Made, FlowScope.Placed Place), long>();

        foreach (var unit in Work.Each(Units))
        {
            _ = walk.Of((unit.Made, unit.Place));
            Make((unit.Made, unit.Place), unit.Times);
        }

        // Every step of a scope a redirect resets takes its share from each redirect that does, all of them met before it.
        var reached = new Dictionary<FlowScope.Placed, Reached>(ReferenceEqualityComparer.Instance);
        var shares = new Dictionary<Scope, ReachedShares>(ReferenceEqualityComparer.Instance);

        foreach (var (_, place) in Work.Each(order).Where(key => key.Made == Made.Resets))
        {
            var scope = ScopeOf(place.Parent);

            if (!shares.TryGetValue(scope, out var shared))
            {
                shares[scope] = shared = new ReachedShares(scope.Resets.Count);
            }

            shared.Expect(reached[place] = scope.Resets.Of(place));
        }

        for (var at = order.Count - 1; at >= 0; at--)
        {
            Work.Step();

            var key = order[at];
            var many = times.GetValueOrDefault(key);

            if (key.Made == Made.Resets)
            {
                shares[ScopeOf(key.Place.Parent)].Give(reached[key.Place], many);
                continue;
            }

            if (key.Made == Made.Visit && ScopeOf(key.Place.Parent) is var scope && shares.TryGetValue(scope, out var shared))
            {
                many = Add(many, shared.Of(scope.Resets.NumberOf(key.Place)) is var share && share > long.MaxValue ? long.MaxValue : (long)share);
            }

            var cap = caps.Of(key.Place).Order;
            against[cap] = Add(against[cap], Times(many, _counts.One(key.Made, key.Place)));

            foreach (var part in Work.Each(parts[key]))
            {
                Make((part.Made, part.Place), Times(many, part.Times));
            }
        }

        return against;

        void Make((Made Made, FlowScope.Placed Place) key, long many) => times[key] = Add(times.GetValueOrDefault(key), many);
    }
}
