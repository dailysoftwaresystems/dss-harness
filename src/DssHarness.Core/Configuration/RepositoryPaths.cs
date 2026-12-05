using DssHarness.Core.Platform;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Where a host may keep its copy of the main checkout: the one rule a host's <c>repositoryPath</c> in config.json and the
/// <c>REPOSITORY_PATH</c> its item's .env sets over it are both held to.
/// </summary>
/// <remarks>
/// It is named absolutely, or from the home directory of the user the host is reached as: a relative path would resolve
/// against whatever directory a transport happens to start in. A home or root directory itself is refused, because the copy
/// is kept identical to the repository, and everything else in the directory would have to go - a root in every spelling
/// Windows reads as whole (<see cref="PlatformPaths.MayNameAWindowsRoot"/>), a drive's or a share's by a device's prefix
/// too, and a path from a root its text cannot place (<c>\\?\GLOBALROOT\...</c>), which may be one; and where the host may
/// run Windows, a home or a root followed by a last part Windows trims away (<c>~/...</c>, <c>C:\ </c>), and a place
/// Windows reads as another wherever it is read whole (<see cref="PlatformPaths.ReadAsAnother"/>), read as the directory
/// it is: the host's writers join names after its last, which keeps one ending in a dot or a space, and its readers drop
/// the separator after it, so <c>~/.../</c> is the home, <c>C:\x\...\</c> <c>C:\x</c>, <c>C:\src\repo </c>
/// <c>C:\src\repo</c> and <c>/ /</c> the root of the host's drive there.
/// </remarks>
public static class RepositoryPaths
{
    /// <summary>
    /// What is wrong with <paramref name="path"/> as where a host keeps its copy, completing a sentence that names it -
    /// <c>repositoryPath '~/..' has a '.' or '..' segment; name the directory directly</c> - or <see langword="null"/>
    /// where nothing is.
    /// </summary>
    /// <param name="path">The path, as it is written.</param>
    /// <param name="allowWindowsPaths">Whether the host may run Windows, so a drive or a share names a directory too: an ssh host's, never a WSL distribution's.</param>
    public static string? Problem(string path, bool allowWindowsPaths)
    {
        ArgumentNullException.ThrowIfNull(path);

        var trimmed = path.TrimEnd('/', '\\');
        // The home in every spelling the host reads as it: where the host may run Windows, a last part of dots and spaces too,
        // which Windows trims away (~/... is the home there).
        var isHome = trimmed == "~" || (allowWindowsPaths && PlatformPaths.IsHomeRelative(path) && PlatformPaths.StaysWhereItStarts(path[2..], windows: true));
        // A root in every spelling Windows reads as whole, where the host may run Windows: by a device's or the object
        // manager's prefix too, \\?\C:\ and \??\C:\ being C:\ itself - and one its text cannot place, which may be one.
        var isRoot = trimmed.Length == 0 || (allowWindowsPaths && PlatformPaths.MayNameAWindowsRoot(path));

        // A POSIX path, or one from the home directory - or, where the host may run Windows, a drive
        // or a share.
        var isAbsolute = PlatformPaths.IsHomeRelative(path)
            || PlatformPaths.IsAbsoluteOn(path, PlatformNames.Linux)
            || (allowWindowsPaths && PlatformPaths.IsWindowsAbsolute(path));

        if (string.IsNullOrWhiteSpace(path) || (!isAbsolute && !isHome))
        {
            return "must be absolute, or start with ~/ for the home directory" + (allowWindowsPaths ? string.Empty : " inside the distribution");
        }

        // Compared as written, a path that steps back up, such as ~/src/.., could still name the home or root directory the
        // next check refuses.
        if (path.Split('/', '\\').Any(segment => segment is "." or ".."))
        {
            return "has a '.' or '..' segment; name the directory directly";
        }

        if (isHome || isRoot)
        {
            return allowWindowsPaths && PlatformPaths.WindowsRoot(path) is null
                ? "starts from a root its text cannot place, no drive's, share's or volume's; name the directory from a drive or a share"
                : "is a home or root directory; name a directory of its own for the copy";
        }

        // A directory, which the host's writers join names to and its own readers make whole, its separator at the end
        // dropped: ~/.../ would be the home there, C:\x\...\ C:\x, 'C:\src\repo ' C:\src\repo and / / the root of its drive -
        // which the copy, kept identical to the repository, would empty of everything else.
        return allowWindowsPaths && PlatformPaths.ReadAsAnother(path, windows: true, directory: true)
            ? @"names a place Windows reads as another wherever it is read whole - a last name ending in a dot or a space, or a name after \\?\ that Windows reads otherwise without it; name a directory whose names Windows keeps as they are spelt"
            : null;
    }
}
