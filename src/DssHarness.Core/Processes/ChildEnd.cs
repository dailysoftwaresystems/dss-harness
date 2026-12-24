namespace DssHarness.Core.Processes;

/// <summary>
/// What a child's exit code says of how it ended, where it did not end itself: the one owner of that, for every build tool
/// and for what one says of a tool it ran.
/// </summary>
/// <remarks>
/// On Linux and macOS a child a signal ended is read as 128 and the signal, as a shell says it; on Windows a crash ends one
/// with its status, 0xC0000005 for one, an exception nobody caught in .NET with 0xE0434352, and what ends a job or a tree
/// commonly with -1. <c>taskkill /F</c> and Task Manager end one with 1, as a failure does, which no code tells: a build
/// tool's own last word does (<see cref="Build.MSBuildEnd"/>, <see cref="Build.Ninja.Stopped"/>).
/// </remarks>
internal static class ChildEnd
{
    /// <summary>What a shell and the runtime add to the signal that ended a child.</summary>
    private const int Signalled = 128;

    /// <summary>The signals something outside ends a process with: hang-up, interrupt, kill and terminate.</summary>
    private static readonly int[] Ending = [1, 2, 9, 15];

    /// <summary>What Windows ends a process with that Ctrl+C or Ctrl+Break ended: STATUS_CONTROL_C_EXIT.</summary>
    private const uint ControlC = 0xC000013A;

    /// <summary>Whether <paramref name="exitCode"/> is of a child that was killed, or crashed: it can have left a file half written.</summary>
    /// <param name="exitCode">The code.</param>
    public static bool Cut(int exitCode)
        => exitCode is -1 or (> Signalled and <= Signalled + 64) || (unchecked((uint)exitCode) >> 28) is 0xC or 0xE;

    /// <summary>
    /// Whether <paramref name="exitCode"/> is of a child that something outside it ended, which says nothing of the code it
    /// was building; never of a crash, which can be the code's own doing. Asked only of a tool that ends with a code of its
    /// own whatever its steps ended with, as make (2), MSBuild (1) and dart do. Ninja, from 1.13, ends with the code of the
    /// step that failed, and cmake hands that on, so of ninja its words alone tell (<see cref="Build.Ninja.Stopped"/>); and
    /// what dotnet refuses to start with can be such a code on Linux and macOS (<see cref="Build.MSBuildEnd"/>).
    /// </summary>
    /// <param name="exitCode">The code.</param>
    public static bool Killed(int exitCode)
        => exitCode == -1 || unchecked((uint)exitCode) == ControlC || Ending.Contains(exitCode - Signalled);
}
