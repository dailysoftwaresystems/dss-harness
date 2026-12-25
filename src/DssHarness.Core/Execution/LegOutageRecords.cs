namespace DssHarness.Core.Execution;

/// <summary>
/// Where each leg's tries of a lost host were kept (<see cref="LegRecords.Outages"/>): one record to a leg - the first
/// named for it, its name compared as a ledger compares legs' names - in the order each leg was first named. The one keeping
/// of them, for a ledger as its run makes it (<see cref="LegLedger"/>), and a saved
/// ledger read back (<see cref="LedgerDocument.Report"/>), so a report never names a leg's tries twice
/// (<see cref="LedgerReport.OutageRecords"/>).
/// </summary>
public sealed class LegOutageRecords
{
    private readonly List<(string Leg, string Record)> _kept = [];
    private readonly Dictionary<string, string> _of = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every record kept, a leg once, in the order each leg was first named.</summary>
    public IReadOnlyList<(string Leg, string Record)> Kept => _kept;

    /// <summary>Keeps <paramref name="record"/> as <paramref name="leg"/>'s, where none is kept for it yet: a leg's first stands.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="record">Where its tries were kept.</param>
    /// <returns>Whether it was kept: the first named for the leg.</returns>
    public bool Keep(string leg, string record)
    {
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(record);

        if (!_of.TryAdd(leg, record))
        {
            return false;
        }

        _kept.Add((leg, record));
        return true;
    }

    /// <summary>Where <paramref name="leg"/>'s tries were kept; <see langword="null"/> where no record is kept for it.</summary>
    /// <param name="leg">The leg.</param>
    public string? Of(string leg) => _of.GetValueOrDefault(leg);
}
