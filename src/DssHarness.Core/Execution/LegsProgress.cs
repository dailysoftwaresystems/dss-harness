using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a tool call's legs do, told as the call's progress (<see cref="CallProgress"/>): how many of those placed have
/// ended, and where each that has not stands until its phases say more (<see cref="PhaseProgress"/>).
/// </summary>
/// <param name="progress">The call's progress.</param>
internal sealed class LegsProgress(CallProgress progress) : ILegRunWatch
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CallProgress.Part> _legs = new(StringComparer.Ordinal);
    private CallProgress.Part? _ended;

    /// <summary>The watch of the legs of the call whose work this is; null where nobody is shown its progress.</summary>
    public static LegsProgress? OfCall() => CallProgress.Current is { } progress ? new LegsProgress(progress) : null;

    /// <inheritdoc/>
    public void Began(RunId run, string runDirectory)
    {
    }

    /// <inheritdoc/>
    public void Placed(IReadOnlyList<LegPlace> legs)
    {
        ArgumentNullException.ThrowIfNull(legs);

        lock (_gate)
        {
            _ended = progress.Begin(new WorkUnderWay("ended", Unit: "leg", Done: 0, Total: legs.Count));

            foreach (var leg in legs)
            {
                _legs[leg.Leg] = progress.Begin(new WorkUnderWay(leg.InACopy ? "waits for its copy of the tree" : "begins", leg.Leg), whole: true);
            }
        }
    }

    /// <inheritdoc/>
    public void CopyMade(string leg) => Now(leg, "begins, its copy of the tree made");

    /// <inheritdoc/>
    public void HostRunNamed(string leg, HostId host, RunId run, string tree) => Now(leg, "runs on its host");

    /// <inheritdoc/>
    public void Ended(LegEntry line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (_gate)
        {
            // One turned away before any was placed is none of those counted.
            if (_legs.Remove(line.Leg, out var leg))
            {
                _ended!.One();
                leg.Dispose();
            }
        }
    }

    /// <inheritdoc/>
    public void OutagesKept(string leg, string record)
    {
    }

    /// <inheritdoc/>
    public void Admitting(string leg, string asking, AdmissionTold told)
    {
        ArgumentNullException.ThrowIfNull(told);

        if (told.Stage != AdmissionStage.Ended)
        {
            Now(leg, told.Stage switch
            {
                AdmissionStage.Memory => "waits for its machine's memory",
                AdmissionStage.Room => "waits for room on its machine's disk",
                AdmissionStage.Lock => "waits for another run in its tree",
                AdmissionStage.Taken => "works",
                _ => "waits in its machine's queue",
            });
        }
    }

    private void Now(string leg, string doing)
    {
        lock (_gate)
        {
            if (_legs.TryGetValue(leg, out var part))
            {
                part.Now(doing);
            }
        }
    }
}
