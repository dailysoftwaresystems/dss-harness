using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// How far one phase of a tool call's legs is, told as the call's progress (<see cref="CallProgress"/>) from the lines its
/// program prints: of a phase that runs its leg's tests, how many are done, counted by the parsers its log is read by
/// (<see cref="PhaseParsers.Counting"/>), so a person is told the counts the run's state tells; of any other, the count its
/// build tool prints of its own steps. A program that prints neither is told by the phase's name alone.
/// </summary>
internal sealed class PhaseProgress : IDisposable
{
    private readonly CallProgress.Part _part;
    private readonly PhaseParsers.TestsCounted? _tests;
    private long _lines;

    private PhaseProgress(CallProgress.Part part, PhaseParsers.TestsCounted? tests) => (_part, _tests) = (part, tests);

    /// <summary>The progress of the phase <paramref name="request"/> asks; null where nobody is shown the progress of the work it is of.</summary>
    /// <param name="request">The phase.</param>
    public static PhaseProgress? Of(PhaseRequest request)
    {
        if (CallProgress.Current is not { } progress)
        {
            return null;
        }

        var tests = request is { Tests: not null, Reads: { } reads } ? PhaseParsers.Counting(reads) : null;

        return new PhaseProgress(progress.Begin(new WorkUnderWay(request.Phase, request.Leg, request.Tests is null ? "step" : "test")), tests);
    }

    /// <summary>Reads one line the program printed, as the log keeps it; called for one line at a time.</summary>
    /// <param name="line">The line.</param>
    public void Read(string line)
    {
        if (_tests is not null)
        {
            var (done, total) = _tests.Read(line, ++_lines);
            _part.Now(done, total);
        }
        else if (PhaseParsers.StepsOf(line) is { } steps)
        {
            _part.Now(steps.Done, steps.Total);
        }
    }

    /// <summary>The phase has ended.</summary>
    public void Dispose() => _part.Dispose();
}
