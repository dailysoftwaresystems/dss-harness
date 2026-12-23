using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>Each phase begun while it is entered (<see cref="PhaseWatch.Enter"/>), as it was asked, and the result files each that ended says it left.</summary>
internal sealed class PhasesAsked : IPhaseWatch
{
    private readonly Lock _gate = new();
    private readonly List<PhaseRequest> _begun = [];
    private readonly Dictionary<string, IReadOnlyList<string>> _reports = new(StringComparer.Ordinal);

    /// <summary>Each phase as it was asked, in the order they began.</summary>
    public IReadOnlyList<PhaseRequest> Begun
    {
        get
        {
            lock (_gate)
            {
                return [.. _begun];
            }
        }
    }

    /// <summary>Each phase's name, the parsers its log is read by, which of its leg's tests it runs, and the names of the result files it left.</summary>
    public IReadOnlyList<string> Said
        => [.. Begun.Select(phase =>
        {
            lock (_gate)
            {
                return $"{phase.Phase}: {(phase.Reads is { } reads ? string.Join(' ', reads.Select(parser => parser.Name)) : "unsaid")}; {phase.Tests?.Which.ToString() ?? "none"}; "
                    + string.Join(' ', _reports.GetValueOrDefault(phase.Phase, []).Select(Path.GetFileName));
            }
        })];

    /// <inheritdoc/>
    public void Began(PhaseRequest request, bool logged, bool stamped, long from)
    {
        lock (_gate)
        {
            _begun.Add(request);
        }
    }

    /// <inheritdoc/>
    public void Ended(PhaseRequest request, int? exitCode, PhaseStop stopped, TimeSpan took)
    {
        var reports = request.Tests?.Reports() ?? [];

        lock (_gate)
        {
            _reports[request.Phase] = reports;
        }
    }

    /// <inheritdoc/>
    public void Cut(PhaseRequest request)
    {
    }
}
