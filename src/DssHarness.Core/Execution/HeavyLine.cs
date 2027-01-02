using System.Text.Json.Serialization;

namespace DssHarness.Core.Execution;

/// <summary>One heavy leg that stands on a machine: whether it holds a slot, what it is expected to cost, and how long it held it so far.</summary>
/// <param name="Holds">Whether it holds a slot.</param>
/// <param name="Minutes">What it is expected to cost, as the queue charges it (<see cref="UnitDurations.CostOf"/>).</param>
/// <param name="HeldMinutes">How long it held its slot when it was asked; nothing where it waits.</param>
public sealed record HeavyStanding([property: JsonRequired] bool Holds, [property: JsonRequired] double Minutes, [property: JsonRequired] double HeldMinutes);

/// <summary>
/// The heavy legs that stand on one machine, as the machine that admits them answers it (<see cref="MachineDispatchQueue.HeavyLine"/>):
/// each as a span of its own clock, never a time of day, so another machine reads it whatever its clock says.
/// </summary>
/// <param name="Units">The holders, then those waiting in the order the queue serves them.</param>
/// <param name="Unread">Why it could not be read, where it could not; it then names no unit.</param>
public sealed record HeavyLine([property: JsonRequired] IReadOnlyList<HeavyStanding> Units, string? Unread = null)
{
    /// <summary>
    /// When each of <paramref name="slots"/> comes free, in minutes from now, once every unit that stands has had its turn: the
    /// holders by what is left of their cost - nothing, for one past it - and each one waiting in the first that comes free.
    /// </summary>
    /// <param name="slots">How many heavy legs the machine runs at once.</param>
    internal PriorityQueue<double, double> Free(int slots)
    {
        var free = new PriorityQueue<double, double>();
        var holders = Units.Where(unit => unit.Holds).ToList();

        foreach (var unit in holders)
        {
            Work.Step();
            var left = Math.Max(0, unit.Minutes - unit.HeldMinutes);
            free.Enqueue(left, left);
        }

        for (var at = holders.Count; at < slots; at++)
        {
            free.Enqueue(0, 0);
        }

        // More holders than slots, as a count that was lowered leaves: the first to end give none back.
        for (var at = slots; at < holders.Count; at++)
        {
            _ = free.Dequeue();
        }

        foreach (var unit in Units.Where(unit => !unit.Holds))
        {
            Work.Step();
            Take(free, unit.Minutes);
        }

        return free;
    }

    /// <summary>Gives the first slot of <paramref name="free"/> that comes free to a unit of <paramref name="minutes"/>.</summary>
    /// <param name="free">When each slot comes free.</param>
    /// <param name="minutes">What the unit costs.</param>
    internal static void Take(PriorityQueue<double, double> free, double minutes)
    {
        var begins = free.Dequeue();
        free.Enqueue(begins + minutes, begins + minutes);
    }
}
