namespace DssHarness.Core.Platform;

/// <summary>
/// The home directory git reads <c>~</c> as - in an include's path and in a condition on the git directory - for a git this
/// process starts, which inherits its environment: <c>HOME</c> where it is set; and on Windows, where it is not, the one git
/// for Windows sets itself as it starts (its <c>setup_windows_environment</c>): <c>HOMEDRIVE</c> and <c>HOMEPATH</c> together
/// where both are set and name a directory, else <c>USERPROFILE</c>. Null where git reads none, and then leaves a <c>~</c> as
/// it stands.
/// </summary>
internal static class GitHome
{
    /// <summary>The home directory git reads, as <paramref name="environment"/> and the system name it; null where none.</summary>
    /// <param name="environment">Reads the environment git inherits.</param>
    /// <param name="isDirectory">Whether a path names a directory.</param>
    public static string? Of(Func<string, string?> environment, Func<string, bool> isDirectory)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(isDirectory);

        if (environment("HOME") is { Length: > 0 } home)
        {
            return home;
        }

        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (environment("HOMEDRIVE") is { Length: > 0 } drive && environment("HOMEPATH") is { Length: > 0 } path && isDirectory(drive + path))
        {
            return drive + path;
        }

        return environment("USERPROFILE") is { Length: > 0 } profile ? profile : null;
    }
}
