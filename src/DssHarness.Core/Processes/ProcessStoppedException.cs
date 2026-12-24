namespace DssHarness.Core.Processes;

/// <summary>
/// A run its caller stopped once its child had started, as the process runner throws it when the child has gone: an
/// <see cref="OperationCanceledException"/>, so every catch of one holds, that carries what the stop could not reach or
/// end - the child's container, a process of its tree - (<see cref="Uncontained"/>), as
/// <see cref="ProcessResult.Uncontained"/> carries it at a run's own end, since a caller that gave up is handed no result
/// to read it from - said once, as that is, by the caller that owns the operation's output (<see cref="UnreachedSaying"/>).
/// Where a line handler of the run failed too, the stop is raised first with what the handlers raised beside it, by the one
/// maker of several raised together (<see cref="Results.KnownCauses.Together"/>): whoever reads the stop, or what it could
/// not reach, reads it as the end what was raised began as (<see cref="Results.KnownCauses.FirstEnd"/>).
/// </summary>
public sealed class ProcessStoppedException : OperationCanceledException
{
    /// <summary>A stop that reached and ended all it was to: said as any cancellation is.</summary>
    /// <param name="token">The caller's token that stopped the run.</param>
    public ProcessStoppedException(CancellationToken token)
        : base(token)
    {
    }

    /// <summary>A stop that could not reach or end all it was to, said in its message as well.</summary>
    /// <param name="uncontained">What it could not reach or end, and why.</param>
    /// <param name="token">The caller's token that stopped the run.</param>
    public ProcessStoppedException(string uncontained, CancellationToken token)
        : base($"The run was stopped, and {uncontained}.", token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uncontained);

        Uncontained = uncontained;
    }

    /// <summary>
    /// What the stop could not reach or end, and why (<see cref="ProcessResult.Uncontained"/>); <see langword="null"/>
    /// where it reached and ended all it was to.
    /// </summary>
    public string? Uncontained { get; }

    /// <summary>The id of each process the stop could not end (<see cref="ProcessResult.Unended"/>).</summary>
    public IReadOnlyList<int> Unended { get; init; } = [];
}
