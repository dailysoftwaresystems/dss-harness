using DssHarness.Core.Processes;

namespace DssHarness.Core.Execution;

/// <summary>
/// The operating system's isolation every phase a leg's work starts runs inside, for as long as that work runs: entered by
/// the run of a leg of a run's machine step on this machine (<see cref="Runs.LegRunRequest.Isolation"/>), read by
/// <see cref="PhaseRunner"/> for each phase that names none of its own and is not left running. The work of one leg holds
/// its own: legs run at once, each in a flow of its own, and what one enters never reaches another's. What the tool itself
/// reads for that work it reads as the work would, with nothing in a place the isolation hides
/// (<see cref="Agents.Isolation.IsolatedFiles"/>).
/// </summary>
/// <remarks>
/// Held for the work alone - the configure, build and test commands, a runner's steps, a sweep's arms, and each program
/// asked what they are to do (<see cref="RunAsync"/>) - and never for a set-up's lines, which the configuration gives and
/// which bring up what outlives the leg, nor for the tool's own git and transports, which start no phase.
/// </remarks>
public static class PhaseIsolation
{
    private static readonly AsyncLocal<HeldIsolation?> Ambient = new();

    /// <summary>The isolation the phases started here run inside; null where none is held.</summary>
    public static ProcessIsolation? Current => Ambient.Value?.Isolation;

    /// <summary>The same, with what is to be forgotten once something has run inside it; null where none is held.</summary>
    internal static HeldIsolation? Held => Ambient.Value;

    /// <summary>Holds <paramref name="isolation"/> for every phase started in this flow until the answer is disposed.</summary>
    /// <param name="isolation">The isolation.</param>
    /// <returns>What puts back the isolation held before.</returns>
    public static IDisposable Enter(ProcessIsolation isolation)
    {
        ArgumentNullException.ThrowIfNull(isolation);

        return Set(new HeldIsolation(isolation));
    }

    /// <summary>
    /// Holds <paramref name="held"/> as <see cref="Enter(ProcessIsolation)"/> holds one, or none where it is null: for what
    /// is asked for a leg's work in another flow than the one that holds it, as of a watch that began there.
    /// </summary>
    /// <param name="held">What was held there.</param>
    /// <returns>What puts back the isolation held before.</returns>
    internal static IDisposable Enter(HeldIsolation? held) => Set(held);

    /// <summary>
    /// Holds none until the answer is disposed: for what the tool reads by itself of a hidden place, and hands on masked -
    /// the runner's secrets - never for a path that anything else names.
    /// </summary>
    /// <returns>What puts back the isolation held before.</returns>
    public static IDisposable Leave() => Set(null);

    /// <summary>
    /// Runs <paramref name="request"/>, a program asked about the work rather than a phase of it - a compiler its version,
    /// ninja its records, ctest its tests - inside the isolation that is held: the work's own files name that program, or say
    /// what it runs.
    /// </summary>
    /// <param name="runner">Runs it.</param>
    /// <param name="request">The program, where it names no isolation of its own.</param>
    /// <param name="cancellationToken">Ends it.</param>
    internal static async Task<ProcessResult> RunAsync(IProcessRunner runner, ProcessRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await runner.RunAsync(request with { Isolation = request.Isolation ?? Current }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Held?.Ran();
        }
    }

    private static Left Set(HeldIsolation? isolation)
    {
        var before = Ambient.Value;
        Ambient.Value = isolation;

        return new Left(before);
    }

    private sealed class Left(HeldIsolation? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}

/// <summary>An isolation that is held (<see cref="PhaseIsolation"/>), and since when what it lets its work write stands.</summary>
/// <param name="isolation">The isolation.</param>
internal sealed class HeldIsolation(ProcessIsolation isolation)
{
    private object _since = new();

    /// <summary>The isolation.</summary>
    public ProcessIsolation Isolation { get; } = isolation;

    /// <summary>The same for as long as nothing has run inside it: what was read of its work's files under another can be otherwise.</summary>
    public object Since => Volatile.Read(ref _since);

    /// <summary>Says that something ran inside it.</summary>
    public void Ran() => Volatile.Write(ref _since, new object());
}
