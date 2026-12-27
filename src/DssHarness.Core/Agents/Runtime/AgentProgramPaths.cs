using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The paths an agent's program is given among its words, each held to the agent's roots and asked of its policy as a read:
/// the one reading of which part of an argument is a path. The argument itself; what follows its first <c>=</c>; what is
/// glued to an option of one letter (<c>-I../include</c>); what follows a response file's <c>@</c>; and what a <c>file:</c>
/// anywhere in it names. Each is a path where it is whole, begins in a home (<c>~/</c>), holds a separator, climbs
/// (<c>..</c>), or names what stands where the program starts - a link that leads elsewhere among them. Only a whole argument
/// that is an address of the web, climbing nowhere, is none.
/// </summary>
/// <remarks>
/// Lexical, and never a program's grammar: a path in a list of several is not told, and what holds that program is the
/// isolation it runs in. So it is with a path inside code written out as an argument (<c>python -c</c>), as with one inside a
/// script's file: that argument is known by its place (<see cref="ProgramJudged.Texts"/>) and is not asked of here.
/// </remarks>
internal static class AgentProgramPaths
{
    private const string FileScheme = "file:";

    /// <summary>Why <paramref name="argument"/> may not be given; null where each path in it leads inside the agent's roots and its policy lets it be read.</summary>
    /// <param name="argument">One argument, as given.</param>
    /// <param name="directory">Where the program starts, which a relative path is read from.</param>
    /// <param name="files">Says what stands there.</param>
    /// <param name="windows">Whether the program starts on Windows, where a <c>\</c> parts a path and a drive begins one.</param>
    /// <param name="reach">The agent's roots and policy.</param>
    public static AgentPolicyAnswer.Denied? Refusal(string argument, string directory, IFileSystem files, bool windows, DecidedPlaces reach)
        => IsAddress(argument)
            ? null
            : Parts(argument, windows).Select(part => Judged(part, directory, files, windows, reach)).FirstOrDefault(denied => denied is not null);

    /// <summary>Whether <paramref name="argument"/> is an address of the web, whole, no part of which climbs.</summary>
    private static bool IsAddress(string argument)
        => (argument.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || argument.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            && !Climbs(argument);

    /// <summary>Whether a name of <paramref name="path"/> is <c>..</c>, by either separator.</summary>
    private static bool Climbs(string path) => path.Split(['/', '\\']).Any(name => name.TrimEnd(' ') == "..");

    /// <summary>Why <paramref name="path"/> may not be given, where it is one: judged where the system opens it, a <c>..</c> after a link taken as the system takes it.</summary>
    private static AgentPolicyAnswer.Denied? Judged(string path, string directory, IFileSystem files, bool windows, DecidedPlaces reach)
    {
        var drive = windows && PlatformPaths.NamesADrive(path);
        var whole = path is ['/', ..] or "~" or ['~', '/', ..]
            || (windows && (path is ['\\', ..] or ['~', '\\', ..] || (drive && path is [_, _, '/' or '\\', ..])));

        if (!whole && !Relative(path, directory, files, windows))
        {
            return null;
        }

        if (ClimbsPastAnUnreadName(path, windows))
        {
            return ConfinedPath.Refused(ConfinedPaths.SpellingRule, $"'{path}' climbs by '..' past a name that is a pattern or none a file has, so where it leads cannot be told").Denied;
        }

        // A home, a share, a device and a drive's own directory are said by the owner of how a path is spelt.
        if ((whole || drive) && ConfinedPaths.Misspelled(path, windows) is not null)
        {
            return reach.Read(path).Denied;
        }

        if (windows && !drive)
        {
            path = Opened(path) ?? string.Empty;
        }

        try
        {
            return path.Length == 0 ? null : reach.Read(files.Opened(path, directory).Path).Denied;
        }
        catch (Exception nowhere) when (Results.KnownCauses.TheAskersPath(nowhere))
        {
            // The system opens nothing by it: code, not a path.
            return null;
        }
    }

    /// <summary>Whether a <c>..</c> of <paramref name="path"/> stands after a name that holds a wildcard, or on Windows a character no name holds.</summary>
    private static bool ClimbsPastAnUnreadName(string path, bool windows)
    {
        var unread = false;

        foreach (var name in path.Split(windows ? ['/', '\\'] : ['/']))
        {
            if (unread && name.TrimEnd(' ') == "..")
            {
                return true;
            }

            unread |= name.AsSpan().ContainsAny('*', '?') || (windows && (name.AsSpan().ContainsAny("<>\"|") || name.Any(char.IsControl)));
        }

        return false;
    }

    /// <summary>
    /// <paramref name="path"/>, no drive's, as Windows opens it, whatever else its text is: each name without the stream after
    /// its <c>:</c>, up to the first that holds a wildcard, which a program may match itself. Null where it holds a
    /// character no name on Windows does, so nothing is opened by it: code, not a path.
    /// </summary>
    private static string? Opened(string path)
    {
        if (path.Any(character => character is '<' or '>' or '"' or '|' || char.IsControl(character)))
        {
            return null;
        }

        var names = path.Split('/', '\\').TakeWhile(name => name.IndexOfAny(['*', '?']) < 0).Select(name => name.IndexOf(':', StringComparison.Ordinal) is var stream and >= 0 ? name[..stream] : name);

        return (path[0] is '/' or '\\' ? "/" : string.Empty) + Path.Combine([".", .. names.Where(name => name.Length > 0)]);
    }

    /// <summary>Whether <paramref name="path"/>, no whole path, is read as one: it holds a separator, climbs, or names what stands in <paramref name="directory"/>.</summary>
    private static bool Relative(string path, string directory, IFileSystem files, bool windows)
    {
        if (path.Length == 0)
        {
            return false;
        }

        if (path == ".." || path.Contains('/', StringComparison.Ordinal) || (windows && path.Contains('\\', StringComparison.Ordinal)))
        {
            return true;
        }

        try
        {
            return files.KindOf(Path.Combine(directory, path)) != PathKind.None || files.IsLink(Path.Combine(directory, path));
        }
        catch (Exception unnamed) when (Results.KnownCauses.FileFailure(unnamed) || unnamed is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>The parts of <paramref name="argument"/> that may be a path, a fixed count of them.</summary>
    private static IEnumerable<string> Parts(string argument, bool windows)
    {
        yield return argument;

        if (argument.IndexOf('=', StringComparison.Ordinal) is var equals and >= 0)
        {
            yield return argument[(equals + 1)..];
        }

        if (argument is ['-', not '-', _, ..])
        {
            yield return argument[2..];
        }

        if (argument is ['@', _, ..])
        {
            yield return argument[1..];
        }

        if (argument.IndexOf(FileScheme, StringComparison.OrdinalIgnoreCase) is var named and >= 0)
        {
            yield return Named(argument[(named + FileScheme.Length)..], windows);

            if (argument.LastIndexOf(FileScheme, StringComparison.OrdinalIgnoreCase) is var last && last > named)
            {
                yield return Named(argument[(last + FileScheme.Length)..], windows);
            }
        }
    }

    /// <summary>
    /// The path a <c>file:</c> address names, by what follows its scheme with any number of slashes: past an empty host or
    /// this machine's, a drive's without the slash before it; one of another host as the share it is.
    /// </summary>
    private static string Named(string rest, bool windows)
    {
        var path = Uri.UnescapeDataString(rest);

        if (path.StartsWith("//", StringComparison.Ordinal))
        {
            var end = path.IndexOf('/', 2);
            var host = end < 0 ? path[2..] : path[2..end];
            path = host.Length == 0 || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? end < 0 ? "/" : path[end..] : path;
        }

        return windows && path is ['/', _, ':', ..] ? path[1..] : path;
    }
}
