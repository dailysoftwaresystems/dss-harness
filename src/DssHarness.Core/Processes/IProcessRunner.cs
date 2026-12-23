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
    /// <exception cref="Results.HarnessException">
    /// On Windows, the program is a batch file - cmd.exe starts it, reading the line it is handed as its own - and an
    /// argument holds what no line carries to it as it is (<see cref="BatchFiles.Unsaid"/>), naming it
    /// (<see cref="Results.HarnessExit.Refused"/>): it would run or change another command than the one asked, and is never
    /// started.
    /// </exception>
    /// <exception cref="ProcessStoppedException">
    /// <paramref name="cancellationToken"/> stopped the run once the child had started, and the child has gone: carrying
    /// what it could not reach or end - its container, a process of its tree - which a stopped run hands no result to read
    /// from.
    /// </exception>
    /// <exception cref="ChildOutputUnreadException">
    /// What the child writes could be read no more while it ran - the system ended a read of it - so the child was stopped:
    /// what was read is a part of what it wrote, and no result; a failure of the machine, unmeasured.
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
    /// Where <paramref name="command"/> is, for whether a program is there at all, without starting it: a name looked up in
    /// the PATH's directories and nowhere else, a path where it names - there; nowhere; or, a name found in none of the
    /// PATH's whole directories where it lists one that is no whole path - which a command reads from the directory it
    /// starts in, not known to a look made before it starts - not established, saying why
    /// (<see cref="Hosts.ProgramFound.Unreadable"/>): no look may claim such a program missing.
    /// </summary>
    /// <param name="command">The name, or path, to find.</param>
    Hosts.ProgramLocation Locate(string command);

    /// <summary>
    /// Where <paramref name="command"/> is for a child that starts in <paramref name="startsIn"/>, without starting it: as
    /// <see cref="Locate(string)"/> looks, but each PATH entry that is no whole path read from <paramref name="startsIn"/>,
    /// as that child's start reads it - so a name found is the file that start would start, for naming the program a child
    /// ran.
    /// </summary>
    /// <param name="command">The name, or path, to find.</param>
    /// <param name="startsIn">The directory the child starts in.</param>
    Hosts.ProgramLocation Locate(string command, string startsIn);

    /// <summary>
    /// The variables a process <see cref="RunAsync"/> starts with <paramref name="environment"/> has: this process's own
    /// beneath it, each name found as the system finds one, and none it is started without (a variable without a value).
    /// What a program the harness starts inherits, for what is read of its variables before it starts.
    /// </summary>
    /// <param name="environment">What the process is started with; a variable without a value is one it is started without.</param>
    IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => ProcessRunner.Sees(environment).AsReadOnly();
}
