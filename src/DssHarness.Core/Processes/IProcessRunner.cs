namespace DssHarness.Core.Processes;

/// <summary>
/// Runs child processes. The single seam through which the harness reaches
/// external tools, so every command is testable without invoking real binaries.
/// </summary>
public interface IProcessRunner
{
    /// <summary>Runs <paramref name="request"/> to completion.</summary>
    /// <exception cref="ExecutableNotFoundException">
    /// The executable named by <see cref="ProcessRequest.FileName"/> is not installed
    /// or not on PATH. Distinct from a non-zero exit code: the tool never ran.
    /// </exception>
    /// <exception cref="ProcessStoppedException">
    /// <paramref name="cancellationToken"/> stopped the run once the child had started, and the child has gone: carrying
    /// what it could not reach or end - its container, a process of its tree - which a stopped run hands no result to read
    /// from.
    /// </exception>
    /// <remarks>
    /// An implementation must invoke <see cref="ProcessRequest.OnStarted"/> once the child is
    /// running, and before any output line. It is how a caller tells this tool's own time apart
    /// from the child's silence: until it is called, a phase is held to the bound on starting
    /// rather than the bound on silence, so one that never calls it has every child judged by how
    /// long it took to start rather than by how long it said nothing.
    /// </remarks>
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The file <see cref="RunAsync"/> would start for <paramref name="command"/>, or <see langword="null"/>
    /// when there is none: a name is looked up in the PATH directories and nowhere else, and a path is
    /// used as given. Used by tool verification rather than running the tool to find out.
    /// </summary>
    string? FindExecutable(string command);

    /// <summary>
    /// The variables a process <see cref="RunAsync"/> starts with <paramref name="environment"/> has: this process's own
    /// beneath it, each name found as the system finds one, and none it is started without (a variable without a value).
    /// What a program the harness starts inherits, for what is read of its variables before it starts.
    /// </summary>
    /// <param name="environment">What the process is started with; a variable without a value is one it is started without.</param>
    IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => ProcessRunner.Sees(environment).AsReadOnly();
}
