using System.ComponentModel;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The start of a program the system had no room for then, as the process runner raises it on this system.</summary>
internal static class NoRoom
{
    /// <summary>The start of <paramref name="program"/> that found none.</summary>
    /// <param name="program">The program.</param>
    public static ProgramStartException For(string program)
        => new(program, $"'{program}' could not be started: no process is left.", new Win32Exception(OperatingSystem.IsWindows() ? 1455 : OperatingSystem.IsMacOS() ? 35 : 11));
}

/// <summary>A machine with no room for one start alone: the first <paramref name="which"/> names, and every other runs.</summary>
/// <param name="inner">Runs every other start.</param>
/// <param name="which">Names the start.</param>
internal sealed class NoRoomOnce(IProcessRunner inner, Func<ProcessRequest, bool> which) : IProcessRunner
{
    private int _met;

    /// <summary>Whether the start was met.</summary>
    public bool Met => Volatile.Read(ref _met) > 0;

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        => which(request) && Interlocked.CompareExchange(ref _met, 1, 0) == 0
            ? Task.FromException<ProcessResult>(NoRoom.For(request.FileName))
            : inner.RunAsync(request, cancellationToken);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
}
