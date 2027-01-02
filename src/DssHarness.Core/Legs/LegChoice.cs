using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Legs;

/// <summary>
/// Where the legs of one command that name no host end first: each machine's heavy line, with the command's own legs added as
/// they are placed, and how long each leg took on each machine before.
/// </summary>
/// <remarks>
/// Every number is an estimate, and a wrong one costs time, never a verdict: a leg's own runs correct it. What is not weighed
/// is the wait for a machine's memory, whose length nothing says. A leg moves only for a machine that ends it sooner by what
/// is known; where nothing says how long it takes, it stays on the first that takes it.
/// </remarks>
/// <param name="machines">How long each leg took on each machine.</param>
/// <param name="repository">The repository, as its main checkout is spelt here.</param>
/// <param name="command">What the times are kept by (<see cref="LegPlacing.Command"/>).</param>
internal sealed class LegChoice(LegMachines machines, string repository, string command)
{
    /// <summary>When each slot of a machine comes free, by the machine that admits its legs; null where nothing says.</summary>
    private readonly Dictionary<HostId, PriorityQueue<double, double>?> _free = [];

    /// <summary>
    /// How long a heavy leg would wait on <paramref name="host"/> to be let start, in minutes: nothing where it admits every leg
    /// at once; null where its rule or its line could not be read.
    /// </summary>
    /// <param name="host">The machine, as it was measured.</param>
    public double? WaitOn(HostReport host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return host.AdmissionUnread is not null ? null : host.Admission is null ? 0 : FreeOn(host)?.Peek();
    }

    /// <summary>Counts <paramref name="leg"/> among those standing on <paramref name="host"/>, for the legs placed after it.</summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="host">The machine it was placed on.</param>
    /// <param name="cold">Whether no build of it is there.</param>
    public void Stands(string leg, HostReport host, bool cold)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.Admission is not null && FreeOn(host) is { } free)
        {
            HeavyLine.Take(free, machines.MinutesOf(repository, command, leg, host.Host.ToString(), cold) ?? UnitDurations.Quantum);
        }
    }

    /// <summary>
    /// Each of <paramref name="hosts"/> weighed for <paramref name="leg"/>. A machine that never ran it so is given, as a guess,
    /// the most another machine took for the same kind; and one that holds a build, what building it there from nothing took,
    /// before any other machine's.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="hosts">Each machine that can take it, with whether no build of it is there.</param>
    public IReadOnlyList<LegWeighed> Weigh(string leg, IReadOnlyList<(HostReport Host, bool Cold)> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);

        var known = hosts.Select(host => (
            host.Host,
            host.Cold,
            Warm: machines.MinutesOf(repository, command, leg, host.Host.Host.ToString(), cold: false),
            FromNothing: machines.MinutesOf(repository, command, leg, host.Host.Host.ToString(), cold: true))).ToList();
        var warm = known.Max(host => host.Warm);
        var fromNothing = known.Max(host => host.FromNothing);

        return [.. known.Select(host =>
        {
            var own = host.Cold ? host.FromNothing : host.Warm;

            return new LegWeighed(
                host.Host.Host.ToString(),
                WaitOn(host.Host),
                own ?? (host.Cold ? fromNothing : host.FromNothing ?? warm ?? fromNothing),
                host.Cold,
                Guess: own is null);
        })];
    }

    private PriorityQueue<double, double>? FreeOn(HostReport host)
    {
        // A WSL distribution's heavy legs stand in this machine's line, which admits them.
        var admits = host.Host.Kind == HostKind.Wsl ? HostId.Local : host.Host;

        if (!_free.TryGetValue(admits, out var free))
        {
            _free[admits] = free = host is { Admission: { } admission, HeavyLine: { Unread: null } line } ? line.Free(admission.Rule.HeavyLegs) : null;
        }

        return free;
    }
}
