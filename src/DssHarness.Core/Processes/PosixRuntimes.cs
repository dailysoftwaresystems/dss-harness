using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Processes;

/// <summary>
/// The installed runtimes the POSIX tools of a Windows machine start by - Git Bash's, which stands in <c>usr\bin</c> of Git for Windows, MSYS2's and
/// Cygwin's. No program that starts by one starts inside MXC's process container, so the container is given no read of the runtime
/// (<see cref="IsolateExec"/>): such a program ends there at once with <see cref="Missing"/>, and git's own programs, which start by none, run as outside.
/// </summary>
internal static class PosixRuntimes
{
    /// <summary>What Windows ends a program with that finds no library it starts by (STATUS_DLL_NOT_FOUND), as a decision writes it.</summary>
    public const string Missing = "0xC0000135";

    /// <summary>The runtimes, by the names Windows loads them by.</summary>
    private static readonly string[] Names = ["msys-2.0.dll", "cygwin1.dll"];

    /// <summary>
    /// Each runtime on a drive of <paramref name="drives"/> - the container reads no other - that a program with <paramref name="path"/> for its PATH could start a tool by: one in a directory of it, and in the <c>usr\bin</c> of each
    /// Git for Windows it names a <c>git.exe</c> of, which that git puts on the PATH of what it starts. None at or below a place in
    /// <paramref name="writable"/>, which is the work's own; each once, in the PATH's order. A few looks a directory, whatever it holds.
    /// </summary>
    /// <param name="path">The program's PATH.</param>
    /// <param name="writable">The places the work writes.</param>
    /// <param name="drives">The root of each drive the container reads.</param>
    /// <param name="exists">Whether a file is there.</param>
    public static IReadOnlyList<string> Of(string? path, IReadOnlyList<string> writable, IReadOnlyList<string> drives, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(writable);
        ArgumentNullException.ThrowIfNull(drives);
        ArgumentNullException.ThrowIfNull(exists);

        return
        [
            .. (path ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(named => named.Trim('"'))
                .Where(named => Path.IsPathFullyQualified(named) && drives.Contains(Path.GetPathRoot(named), StringComparer.OrdinalIgnoreCase))
                .SelectMany(named => exists(Path.Combine(named, "git.exe")) ? (string[])[named, Path.Combine(named, "..", "usr", "bin"), Path.Combine(named, "..", "..", "usr", "bin")] : [named])
                .Select(folder => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(folder => !writable.Any(place => PathContainment.IsBelow(Path.TrimEndingDirectorySeparator(place), folder, StringComparison.OrdinalIgnoreCase)))
                .SelectMany(folder => Names.Select(name => Path.Combine(folder, name)))
                .Where(exists),
        ];
    }
}
