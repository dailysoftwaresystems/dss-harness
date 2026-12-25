using System.ComponentModel;

namespace DssHarness.Core.Processes;

/// <summary>
/// Raised when a program could not be started: it is missing, or it exists and the operating system
/// refused to run it, because it is not a program for this machine, may not be run, or needs an
/// interpreter or loader that is missing. Distinct from a non-zero exit code: the program never ran,
/// so callers can report "the instrument could not run" rather than "the command failed".
/// </summary>
public class ProgramStartException(string fileName, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>The program that could not be started, as it was named.</summary>
    public string FileName { get; } = fileName;

    /// <summary>
    /// Whether the system had no room for one more process then - no process, memory or open file left to give - and would
    /// start any program no better: nothing of this one, which may well start later (<see cref="Results.Unanswered"/>). Read
    /// from the system's own error, by the numbers each system gives those causes.
    /// </summary>
    public bool NoRoom { get; } = innerException is Win32Exception { NativeErrorCode: var error } && IsNoRoom(error);

    /// <summary>
    /// Whether <paramref name="error"/> is one a start fails with where the system has no room for it. Windows: too many open
    /// files (4), not enough memory (8, 14), no system resources (1450), the commit limit (1455), no quota left (1816). Elsewhere: no memory (12),
    /// too many open files, the system's and this process's (23, 24), and no process to give, EAGAIN, macOS's 35 and Linux's 11.
    /// </summary>
    /// <param name="error">The system's error number.</param>
    private static bool IsNoRoom(int error)
        => OperatingSystem.IsWindows() ? error is 4 or 8 or 14 or 1450 or 1455 or 1816
            : error is 12 or 23 or 24 || error == (OperatingSystem.IsMacOS() ? 35 : 11);
}
