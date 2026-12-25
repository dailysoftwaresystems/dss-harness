using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The one owner of the long name a Windows short name of a program stands for: the heavy check and a set-up's confinement
/// (<see cref="SetUps.SetUpConfinement"/>) read a program so through the place its command runs in
/// (<see cref="Execution.CommandPlace.LongName"/>), with that place's file system, PATH and system.
/// </summary>
public static class ProgramFiles
{
    /// <summary>The ends Windows tries a program's name with, in its order, the name as it is first: <c>PATHEXT</c>'s, and PowerShell's script.</summary>
    private static readonly string[] WindowsProgramEnds = [string.Empty, ".com", ".exe", ".bat", ".cmd", ".ps1"];

    /// <summary>
    /// Every name a file may hold that a process starts as the program <paramref name="program"/> names, whichever way that
    /// process starts one: on Windows the word as it is, with each end Windows tries (<c>PATHEXT</c>'s, and PowerShell's
    /// script), and as this tool's own start and CreateProcess read it (<see cref="ProcessRunner.WithWindowsExtension"/>) - a
    /// wrapper's own start being one no reading here tells; elsewhere the word alone. Each once, the word first. A fixed count.
    /// </summary>
    /// <param name="program">The word that names the program, by its name or its path.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    internal static IReadOnlyList<string> StartedAs(string program, bool windows)
    {
        ArgumentNullException.ThrowIfNull(program);

        return windows
            ? [.. WindowsProgramEnds.Select(end => program + end).Append(ProcessRunner.WithWindowsExtension(program)).Distinct(StringComparer.OrdinalIgnoreCase)]
            : [program];
    }

    /// <summary>
    /// The file a command starts as <paramref name="program"/>: the file its path names, read against
    /// <paramref name="directory"/>, as the runner starts it (<see cref="ProcessRunner.ProgramAtPath"/>: on Windows its own
    /// name read as Windows reaches a file by it, with <c>.exe</c> where it names none) - or the first
    /// <paramref name="pathVariable"/> holds, as a process started there looks one up, an entry that is no whole path read
    /// from there. Null where there is none, and for a word that is no program's name at all.
    /// </summary>
    /// <param name="program">The word that names the program.</param>
    /// <param name="directory">Where the command starts.</param>
    /// <param name="files">The file system the command runs over.</param>
    /// <param name="pathVariable">The PATH the command is started with.</param>
    /// <param name="windows">Whether the command runs on Windows.</param>
    private static string? FileOf(string program, string directory, IFileSystem files, string? pathVariable, bool windows)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(files);

        try
        {
            if (!ProcessRunner.IsPath(program))
            {
                return ProcessRunner.ProgramOnPath([program], pathVariable, windows, files.FileExists, () => directory);
            }

            var file = ProcessRunner.ProgramAtPath(Path.Combine(directory, program), windows);

            return files.FileExists(file) ? file : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// The program <paramref name="word"/> names by a Windows short name (<c>TERRAF~1</c>), as the machine the command runs
    /// on names it: the file a process starts by it - by its path, read from where the command starts, or the first the
    /// PATH holds, the word as it is or with each end Windows tries - its last name the one the file system holds for it
    /// (<see cref="IFileSystem.FinalPathAt"/>), the path before it as the word spells it. The word as it is where the command
    /// runs on a system that gives no short names. Null where no such file is found, and where the file is a link, whose
    /// own name is not the program's.
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    /// <param name="directory">Where the command starts.</param>
    /// <param name="files">The file system the command runs over.</param>
    /// <param name="pathVariable">The PATH the command is started with.</param>
    /// <param name="windows">Whether the command runs on Windows.</param>
    /// <exception cref="UntoldPathException">Where the program file found leads cannot be told past a place, which is named: never read as the word spells it.</exception>
    public static string? LongName(string word, string directory, IFileSystem files, string? pathVariable, bool windows)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(files);

        if (!windows)
        {
            return word;
        }

        try
        {
            var file = WindowsProgramEnds.Select(end => FileOf(word + end, directory, files, pathVariable, windows)).OfType<string>().FirstOrDefault();

            if (file is null || files.IsLink(file))
            {
                return null;
            }

            return word[..(word.LastIndexOfAny(['/', '\\']) + 1)] + Path.GetFileName(files.FinalPathAt(file));
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception) || exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
