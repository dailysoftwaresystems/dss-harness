using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The one owner of the long name a Windows short name of a program stands for: the heavy check and a set-up's confinement
/// read a program so (<see cref="CommandAnalysis.Commands(IReadOnlyList{string}, bool, bool, Func{string, string})"/>), each with the file system, the
/// PATH and the system of the place its command runs.
/// </summary>
public static class ProgramFiles
{
    /// <summary>The ends Windows tries a program's name with, in its order, the name as it is first: <c>PATHEXT</c>'s, and PowerShell's script.</summary>
    private static readonly string[] WindowsProgramEnds = [string.Empty, ".com", ".exe", ".bat", ".cmd", ".ps1"];

    /// <summary>
    /// The file a command starts as <paramref name="program"/>: the file its path names, read against
    /// <paramref name="directory"/>, with Windows's <c>.exe</c> where it names none - or the first <paramref name="pathVariable"/>
    /// holds, as a process looks one up. Null where there is none, and for a word that is no program's name at all.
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
                return ProcessRunner.ProgramOnPath([program], pathVariable, windows, files.FileExists);
            }

            var full = Path.GetFullPath(Path.Combine(directory, program));

            return new[] { full, windows && !Path.HasExtension(full) ? full + ".exe" : null }.OfType<string>().FirstOrDefault(files.FileExists);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// The program <paramref name="word"/> names by a Windows short name (<c>TERRAF~1</c>), as the machine the command runs
    /// on names it (<see cref="CommandAnalysis.Commands(IReadOnlyList{string}, bool, bool, Func{string, string})"/>): the file a process starts by it -
    /// by its path, or the first the PATH holds, the word as it is or with each end Windows tries - its last name the one
    /// the file system holds for it (<see cref="IFileSystem.FinalPathAt"/>), the path before it as the word spells it. The
    /// word as it is where the command runs on a system that gives no short names. Null where no such file is found; where
    /// the file is a link, whose own name is not the program's; and where the word names it by a relative path in a string
    /// the shell runs (<paramref name="directory"/> null), whose commands may move before it runs.
    /// </summary>
    /// <param name="word">The word that names the program.</param>
    /// <param name="directory">Where the command starts; null for a string the shell runs.</param>
    /// <param name="ground">Where a string the shell runs starts, which a program found on the PATH is looked up from.</param>
    /// <param name="files">The file system the command runs over.</param>
    /// <param name="pathVariable">The PATH the command is started with.</param>
    /// <param name="windows">Whether the command runs on Windows.</param>
    public static string? LongName(string word, string? directory, string ground, IFileSystem files, string? pathVariable, bool windows)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(files);

        if (!windows)
        {
            return word;
        }

        if (ProcessRunner.IsPath(word) && !Path.IsPathRooted(word) && directory is null)
        {
            return null;
        }

        try
        {
            var file = WindowsProgramEnds.Select(end => FileOf(word + end, directory ?? ground, files, pathVariable, windows)).OfType<string>().FirstOrDefault();

            if (file is null || files.IsLink(file))
            {
                return null;
            }

            return word[..(word.LastIndexOfAny(['/', '\\']) + 1)] + Path.GetFileName(files.FinalPathAt(file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
