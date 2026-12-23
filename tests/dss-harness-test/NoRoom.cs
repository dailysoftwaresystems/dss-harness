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
