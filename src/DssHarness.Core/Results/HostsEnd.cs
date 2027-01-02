using DssHarness.Core.Output;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Results;

/// <summary>
/// The end a host's whole run ended on, as the machine that sent it there carries it
/// (<see cref="HarnessException.OfAHost"/>): the host, its command, the code and the words of it apart from the sentence that
/// names the legs it was run for - so the end several legs of one host met alike is known for one, and said once with each of
/// them named (<see cref="KnownCauses.EndsOfTheRun"/>).
/// </summary>
/// <param name="Host">The host, as a message names it: <c>ssh pi</c>.</param>
/// <param name="Command">The command it ran.</param>
/// <param name="ExitCode">The code the command ended with there.</param>
/// <param name="Words">What it said as it ended, as this machine says it; <see langword="null"/> where it said nothing.</param>
/// <param name="Legs">The legs it was run for, in the order they were selected: one as a host's answer is read.</param>
/// <param name="Stopped">
/// Whether the command was stopped there and the end is what it met beside that stop
/// (<see cref="Execution.LedgerDocument.MetBesideTheStop"/>): its code and its words are then that end's, never the stop's.
/// </param>
public sealed record HostsEnd(string Host, string Command, int ExitCode, string? Words, IReadOnlyList<string> Legs, bool Stopped = false)
{
    /// <summary>
    /// What the starts of the command that failed before anything ran there said, of each leg one failed so for, in the order
    /// of its legs: said beside the end (<see cref="Said"/>), and no part of what makes two ends the same
    /// (<see cref="Cause"/>), for a start that failed is why a leg was started again, never why it ended.
    /// </summary>
    public IReadOnlyList<(string Leg, IReadOnlyList<string> Said)> Retried { get; init; } = [];

    /// <summary>Who can mend it, as the host said it (<see cref="Execution.LedgerDocument.Mend"/>); null where its code tells.</summary>
    public EndMend? Mend { get; init; }

    /// <summary>What one end of a host's has in common with another that is the same: all of it but the legs it was met for, and how often each was started.</summary>
    internal (string Host, string Command, int ExitCode, string? Words, bool Stopped) Cause => (Host, Command, ExitCode, Words, Stopped);

    /// <summary>This end, of the one leg it was met for, met after the starts that said <paramref name="said"/>, in order, before any it says already.</summary>
    /// <param name="said">What each such start said.</param>
    internal HostsEnd After(IReadOnlyList<string> said)
        => this with { Retried = [(Legs.Single(), [.. said, .. Retried.SelectMany(retried => retried.Said)])] };

    /// <summary>
    /// The end as this machine says it: that the host refused the run, or - where a failure of a file ended it, which refuses
    /// nothing - that it ended it, for which legs, and what it said; then what the starts before it said (<see cref="Retried"/>),
    /// once where each leg's said the same, and of which legs where they did not. The one sentence of it, for an end raised and
    /// one said on a leg's line alike.
    /// </summary>
    internal string Said
        => $"{Host} {(HarnessExit.RefusesTheRun(ExitCode) ? "refused" : "ended")} '{Command}' for {(Legs.Count == 1 ? "leg" : "legs")} "
            + $"{ReportText.Listed(Legs.Select(leg => $"'{leg}'"), "and")}{(Stopped ? ", as it was stopped there" : string.Empty)}: {Words ?? $"it exited {ExitCode} and said nothing more"}{Restarts()}";

    /// <summary>What <see cref="Said"/> says of the starts before the end; nothing where none failed. Linear in what they said.</summary>
    private string Restarts()
    {
        if (Retried.Count == 0)
        {
            return string.Empty;
        }

        // GroupBy keeps the order each was first met in, so legs whose starts said the same are named together where the first is.
        var alike = Retried.GroupBy(retried => HostRestarts.Retried(retried.Said), retried => $"'{retried.Leg}'", StringComparer.Ordinal).ToList();

        return alike is [var only] && Retried.Count == Legs.Count
            ? $" ({(Legs.Count == 1 ? string.Empty : "each ")}{only.Key})"
            : $" ({string.Join("; ", alike.Select(group => $"{(group.Count() == 1 ? "leg" : "legs")} {ReportText.Listed(group, "and")} {group.Key}"))})";
    }
}
