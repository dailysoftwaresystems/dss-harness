namespace DssHarness.Core.Platform;

/// <summary>
/// How a path reads on a platform, decided from its text alone.
/// </summary>
/// <remarks>
/// From the text rather than by asking this machine, so a configuration is judged the same wherever
/// it is read - including a path meant for a platform this machine is not. The machine that uses a
/// path reads the same text the same way, so the two cannot disagree about it.
/// </remarks>
public static class PlatformPaths
{
    /// <summary>
    /// How paths compare on <paramref name="platform"/>, for a collection keyed or ordered by them: case insensitive on
    /// Windows.
    /// </summary>
    /// <param name="platform">The platform.</param>
    public static StringComparer PathComparer(this IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);

        return StringComparer.FromComparison(platform.PathComparison);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is absolute on a <paramref name="platformKey"/> machine: a
    /// drive or a share on Windows (<see cref="IsWindowsAbsolute"/>), a leading <c>/</c> everywhere else.
    /// </summary>
    /// <param name="path">The path as a configuration spells it.</param>
    /// <param name="platformKey">The platform that reads it.</param>
    public static bool IsAbsoluteOn(string path, string? platformKey)
        => IsAbsolute(path, PlatformNames.Same(platformKey, PlatformNames.Windows));

    /// <summary>
    /// Whether <paramref name="path"/> is absolute as the system that reads it reads one, whichever system this process runs
    /// on: on Windows (<paramref name="windows"/>) a drive's, a share's or a device's (<see cref="IsWindowsAbsolute"/>), and
    /// on Linux and macOS one that begins with <c>/</c> - each as .NET reads a fully qualified path on that system
    /// (src/libraries/Common/src/System/IO/PathInternal.Windows.cs and PathInternal.Unix.cs, <c>IsPartiallyQualified</c>),
    /// which <see cref="Path.IsPathFullyQualified(string)"/> answers for this process's system alone.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    public static bool IsAbsolute(string path, bool windows)
    {
        ArgumentNullException.ThrowIfNull(path);

        return windows ? IsWindowsAbsolute(path) : path.StartsWith('/');
    }

    /// <summary>
    /// What a variable listing places separates them by on the system that reads it, whichever system this process runs on:
    /// <c>;</c> on Windows (<paramref name="windows"/>), <c>:</c> on Linux and macOS - as .NET's
    /// <see cref="Path.PathSeparator"/> is on each, and as a tool reading such a list splits it there (Go's
    /// <c>filepath.SplitList</c>, by <c>os.PathListSeparator</c>, which kubectl reads KUBECONFIG by).
    /// </summary>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    public static char ListSeparator(bool windows) => windows ? ';' : ':';

    /// <summary>
    /// <paramref name="at"/> with <paramref name="names"/> below it, each after the separator of the system that reads it -
    /// a backslash on Windows (<paramref name="windows"/>), a <c>/</c> on Linux and macOS - none added after one that system
    /// reads as a separator, and an empty name passed over, as <see cref="Path.Combine(string[])"/> does for this process's
    /// system alone. The one joining of a place's names for a reader of a given system, whichever system this process runs
    /// on; each name kept as it is spelt, a separator inside it read as that system reads it. On Windows none is added after
    /// a drive's letter and colon alone either, as the programs reading the places a variable names join them: Go's
    /// <c>filepath.Join</c> (path/filepath/path_windows.go, <c>join</c>: <c>Join(`C:`, `f`) = `C:f`</c>, "keep the path
    /// relative to the current directory on a drive") and Python's <c>ntpath.join</c> (Lib/ntpath.py: a separator only
    /// <c>if result_path and result_path[-1] not in seps</c>, and a drive whose last character is a colon joined with none),
    /// where .NET's <see cref="Path.Combine(string[])"/> adds one - so <c>APPDATA=C:</c> names <c>C:gcloud</c> to gcloud,
    /// the folder <c>gcloud</c> in whatever directory is current on that drive for the process reading it, which is no whole
    /// path (<see cref="TryMadeWhole"/>).
    /// </summary>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="at">Where the names begin.</param>
    /// <param name="names">The names below it, in order.</param>
    public static string Joined(bool windows, string at, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(names);

        var joined = new System.Text.StringBuilder(at);

        foreach (var name in names)
        {
            ArgumentNullException.ThrowIfNull(name);

            if (name.Length == 0)
            {
                continue;
            }

            if (joined.Length > 0 && !(joined[^1] == '/' || (windows && (joined[^1] == '\\' || (joined.Length == 2 && joined[1] == ':')))))
            {
                joined.Append(windows ? '\\' : '/');
            }

            joined.Append(name);
        }

        return joined.ToString();
    }

    /// <summary>
    /// <paramref name="place"/> - a place Windows names by itself, whichever system this process runs on: what a mount table
    /// says a mount mounts, what a drive letter's link stands for, the folder a share serves - with each name of
    /// <paramref name="below"/> after it, either separator splitting them, an empty name passed over, a backslash before
    /// each and none at its end; a drive with no name after it is its root, <c>C:\</c>. None of those names a directory
    /// current on a drive - the object manager reads <c>\??\C:</c> followed by <c>\x</c> as <c>C:\x</c>, and <c>drvfs</c>
    /// mounts <c>C:</c> as the drive - so a drive's letter and colon alone there is its root, and what this yields is
    /// whole (<see cref="IsWindowsAbsolute"/>), never the letter and colon alone that Windows reads as whatever directory
    /// is current on that drive (<c>GetFullPathNameW</c>; "Naming Files, Paths, and Namespaces"). The one joining of such
    /// a place, where <see cref="Joined"/> joins one as a program reading a variable does.
    /// </summary>
    /// <param name="place">The place: a drive's, by its letter and colon and what follows, or a share's; either separator.</param>
    /// <param name="below">The names below it, each of which may hold more, split at either separator.</param>
    public static string WindowsPlaceBelow(string place, IEnumerable<string> below)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(below);

        var joined = new System.Text.StringBuilder(place.Replace('/', '\\').TrimEnd('\\'));

        foreach (var names in below)
        {
            ArgumentNullException.ThrowIfNull(names);

            foreach (var name in names.Split('\\', '/'))
            {
                if (name.Length > 0)
                {
                    joined.Append('\\').Append(name);
                }
            }
        }

        return joined.Length == 2 && NamesADrive(joined.ToString()) ? joined.Append('\\').ToString() : joined.ToString();
    }

    /// <summary>
    /// Whether <paramref name="path"/> is absolute on some platform: a leading <c>/</c>, or a drive
    /// or a share. What a setting read on any machine, for a machine it cannot tell, may be.
    /// </summary>
    /// <param name="path">The path as a configuration spells it.</param>
    public static bool IsAbsoluteOnAnyPlatform(string path)
        => IsAbsoluteOn(path, PlatformNames.Linux) || IsAbsoluteOn(path, PlatformNames.Windows);

    /// <summary>
    /// Whether <paramref name="path"/> is rooted on some platform: a leading separator of either kind,
    /// or a drive - <c>C:tools</c> among them, which Windows reads against that drive. What a setting
    /// that names a place inside the tree may never be, on whichever machine reads it.
    /// </summary>
    /// <param name="path">The path as a configuration spells it.</param>
    public static bool IsRootedOnAnyPlatform(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.StartsWith('/') || path.StartsWith('\\') || NamesADrive(path);
    }

    /// <summary>
    /// Whether <paramref name="path"/> climbs out of the directory it is relative to: a <c>..</c> part, whichever slash
    /// separates it. The one test, which every setting and record naming a place inside a tree asks, on whichever machine
    /// reads it.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static bool ClimbsOut(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return NamesClimbOut(path.Split('/', '\\'));
    }

    /// <summary>
    /// Whether <paramref name="names"/> - the names of a path relative to a directory, as the system the path is of separates
    /// them - climb out of it: a <c>..</c> among them, the one test <see cref="ClimbsOut"/> asks of a path's text, asked of a
    /// path of this system, whose names a <c>\</c> does not part on Linux and macOS.
    /// </summary>
    /// <param name="names">The names.</param>
    public static bool NamesClimbOut(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Any(part => part == "..");
    }

    /// <summary>
    /// Whether <paramref name="path"/> starts from the home directory of whoever reads it: <c>~/</c>,
    /// which each machine expands against its own.
    /// </summary>
    /// <param name="path">The path as a configuration spells it.</param>
    public static bool IsHomeRelative(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.StartsWith("~/", StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is rooted at a drive - <c>C:\</c> or <c>C:/</c> - names a share or a device by two
    /// separators (<see cref="NamesAShare"/>), or begins with a separator, either kind, and a <c>?</c>, the object
    /// manager's own names (<c>\??\</c>) - a drive's, a share's or a device's alike: what Windows reads as absolute
    /// wherever it is said, as .NET reads a fully qualified path there (<see cref="Path.IsPathFullyQualified(string)"/>).
    /// The one reading of that from a path's text, a configuration's or what a link on Windows keeps.
    /// </summary>
    /// <param name="path">The path as a configuration spells it, or as a link says it.</param>
    /// <remarks>
    /// <c>C:tools</c> is not: it is relative to whatever directory that drive was last in.
    /// </remarks>
    public static bool IsWindowsAbsolute(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var drive = path.Length >= 3
            && char.IsAsciiLetter(path[0])
            && path[1] == ':'
            && path[2] is '\\' or '/';

        return drive || NamesAShare(path) || (path.Length >= 2 && path[0] is '\\' or '/' && path[1] == '?');
    }

    /// <summary>
    /// Whether <paramref name="path"/> begins with two separators, either kind - <c>\\server\share</c>, <c>//server</c>, a
    /// device's <c>\\?\</c> - which Windows reads as a share or a device, never a place on a drive.
    /// </summary>
    /// <param name="path">The text to read.</param>
    public static bool NamesAShare(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length >= 2 && path[0] is '\\' or '/' && path[1] is '\\' or '/';
    }

    /// <summary>
    /// The place on a drive that <paramref name="path"/> names as a system beside Windows spells it - <c>/c/x</c> as Git Bash and MSYS spell <c>C:\x</c>, <c>/cygdrive/c/x</c> as
    /// Cygwin does, <c>/mnt/c/x</c> as WSL does by default - as Windows spells it; null where the path spells no drive so. The one reading of such a spelling on Windows, which keeps no
    /// table of another system's mounts; inside a distribution, that table is read (<see cref="Hosts.WindowsMountTable"/>).
    /// </summary>
    /// <param name="path">The path.</param>
    public static string? WindowsDriveOfAMount(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        foreach (var mount in new[] { "/", "/cygdrive/", "/mnt/" })
        {
            if (path.StartsWith(mount, StringComparison.OrdinalIgnoreCase)
                && path.Length > mount.Length
                && char.IsAsciiLetter(path[mount.Length])
                && (path.Length == mount.Length + 1 || path[mount.Length + 1] == '/'))
            {
                return $"{char.ToUpperInvariant(path[mount.Length])}:\\{path[(mount.Length + 1)..].TrimStart('/')}";
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> starts with a drive letter, as <c>C:tools</c> and
    /// <c>C:\tools</c> both do. Windows reads either as naming a place on that drive.
    /// </summary>
    /// <param name="path">The text to read.</param>
    public static bool NamesADrive(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
    }

    /// <summary>
    /// The root of <paramref name="path"/> as Windows reads it from its text, either separator in every spelling: a
    /// drive's (<c>C:\</c>, or <c>C:</c> where no separator follows), a share's (<c>\\machine\share</c>), either of those by
    /// a device's or the object manager's prefix (<c>\\?\C:\</c>, <c>\\.\C:\</c>, <c>\??\C:\</c>,
    /// <c>\\?\UNC\machine\share</c>, <c>\??\UNC\machine\share</c>), a volume by its number by such a prefix
    /// (<c>\\?\Volume{...}\</c>), or the separator a path rooted on no drive begins with; empty where it is relative. The
    /// one reading of a Windows path's root, on every system (<see cref="Root"/> on Windows itself), with <c>UNC</c> in any
    /// case and the object manager's prefix by either separator too, as <see cref="IsWindowsAbsolute"/> reads such a path
    /// whole.
    /// </summary>
    /// <returns>
    /// The root as <paramref name="path"/> spells it; null where its text cannot place it - a prefix naming any other device
    /// or none (<c>\\?\GLOBALROOT\Device\...</c>, <c>\\.\pipe\...</c>, <c>\\.\PhysicalDrive0</c>, <c>\\?\</c>), whose own
    /// name runs on through parts no text tells the number of, and a separator and a <c>?</c> that begin no prefix
    /// (<c>\?x</c>), read as whole and from no root at all. .NET says such a root ends at the device's first name; this
    /// says it is not known, so a check that refuses a root errs to refusing it too (<see cref="MayNameAWindowsRoot"/>).
    /// </returns>
    /// <param name="path">The path as it is spelt.</param>
    public static string? WindowsRoot(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!HasWindowsDevicePrefix(path))
        {
            return NamesAShare(path) ? path[..ShareEnd(path, 2)]
                : NamesADrive(path) ? path[..(path.Length > 2 && IsSeparator(path[2]) ? 3 : 2)]
                : path.Length > 1 && IsSeparator(path[0]) && path[1] == '?' ? null
                : path.Length > 0 && IsSeparator(path[0]) ? path[..1]
                : string.Empty;
        }

        if (NamesAShareByItsPrefix(path))
        {
            return path[..ShareEnd(path, 8)];
        }

        var name = DeviceName(path);

        // The separator after the device's name is the root's, where one is there.
        return IsDriveName(name) || IsVolumeName(name) ? path[..Math.Min(4 + name.Length + 1, path.Length)] : null;
    }

    /// <summary>
    /// The root of <paramref name="path"/> as this machine's system reads it from its text: on Windows
    /// <see cref="WindowsRoot"/>'s, null where its text cannot place it; elsewhere <c>/</c> where it begins with one, and
    /// empty where it does not. The one reading of a root on this machine - where a walk of a path's names begins, and
    /// what two paths are compared by before their names - which .NET's own does not give
    /// (<see cref="Path.GetPathRoot(string)"/>): it reads a share by a device's prefix only by <c>UNC</c> in upper case,
    /// and any other device as rooted at its first name.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static string? Root(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return OperatingSystem.IsWindows() ? WindowsRoot(path) : path.StartsWith('/') ? "/" : string.Empty;
    }

    /// <summary>
    /// <paramref name="path"/> without the device's or the object manager's prefix it begins with, either separator
    /// (<c>\\?\</c>, <c>\\.\</c>, <c>\??\</c>): a drive's path after one as it is spelt (<c>\\?\C:\x</c> is <c>C:\x</c>), a
    /// share's after its <c>UNC</c> by the two separators that name a share (<c>\??\UNC\machine\share\x</c> is
    /// <c>\\machine\share\x</c>); the very string given where it begins with none; null where the prefix names no drive and
    /// no share - a volume by its number, a pipe, the object manager's own tree - whose place on a drive or a share its text
    /// cannot tell. The one reading of a path by a device's prefix as the place on a drive or a share it names.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static string? WindowsUndeviced(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return !HasWindowsDevicePrefix(path) ? path
            : NamesAShareByItsPrefix(path) ? @"\\" + path[8..]
            : IsDriveName(DeviceName(path)) ? path[4..]
            : null;
    }

    /// <summary>
    /// Whether <paramref name="path"/> may name a root alone as Windows reads its text (<see cref="WindowsRoot"/>): its
    /// root with nothing after it but what Windows reads as that root itself (<see cref="StaysWhereItStarts"/> as Windows
    /// reads it: separators, <c>.</c> parts, <c>..</c> parts taking back what came before them, and a last part of dots and
    /// spaces alone, which Windows trims away) - a drive's, a share's, or either of them, or a volume, by a device's or the
    /// object manager's prefix, whichever spelling Windows reads as whole names it, <c>C:\.</c>, <c>C:\...</c> and
    /// <c>\\machine\share\x\..</c> as much as <c>C:\</c> - or a root its text cannot place, which may be one. The one test
    /// every check that refuses a root asks, erring to refusing what cannot be told.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static bool MayNameAWindowsRoot(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return WindowsRoot(path) is not { } root || (root.Length > 0 && StaysWhereItStarts(path[root.Length..], windows: true));
    }

    /// <summary>
    /// Whether <paramref name="path"/>, read from where it starts, names that place itself as a system takes its parts
    /// making a whole path of it (<see cref="PartsBelow"/>): they leave none, as <c>.</c>, <c>x/..</c> and nothing at all
    /// do - and, as Windows reads it, <c>...</c> and <c>. </c> too, which it trims away at a path's end, where
    /// <c>.../</c> keeps the name. The one reading of what a path's parts leave that every check of a root or a home asks.
    /// </summary>
    /// <param name="path">The path, from where it starts, as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it, at either separator; else as Linux and macOS read it, at <c>/</c>.</param>
    public static bool StaysWhereItStarts(string path, bool windows)
    {
        ArgumentNullException.ThrowIfNull(path);

        return PartsBelow(path, windows) is [];
    }

    /// <summary>
    /// <paramref name="path"/> made whole as a system makes a whole path of its text: on Windows
    /// (<paramref name="windows"/>) from its root - a drive's with its separator or a share's, a device's prefix naming
    /// either read as the place it names (<see cref="WindowsUndeviced"/>) - each separator a backslash and its parts as
    /// Windows takes them (<see cref="PartsBelow"/>), as <see cref="Path.GetFullPath(string)"/> answers there; on Linux and
    /// macOS from <c>/</c>, its parts as they take them. No separator at its end but a drive's root's. Null where it is not
    /// whole in that form - relative, rooted at no drive, from a drive with no separator but by a device's prefix, which is
    /// never read from a current directory (<c>\\.\C:</c> is <c>C:\</c>) - names a device that is no drive and no share, or
    /// is a form Windows reads as another place (<see cref="ReadAsAnother"/>), which no reader can be handed. A directory
    /// (<paramref name="directory"/>) is read as every program reading what it holds reads it, before the separator that
    /// program adds (<see cref="NamesOnWindows"/>): <c>C:\x\gh.</c> is <c>C:\x\gh</c>, and <c>C:\x\gh </c> and
    /// <c>C:\x\gh..</c>, whose last names that separator keeps, are forms Windows reads as another place. The one reading of
    /// a place the user keeps credentials in, configured or named by a variable, that every reader is handed and every check
    /// of one judges, on whichever machine reads it: what it answers, every later reading leaves as it is.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is made whole as Windows makes one; else as Linux and macOS do.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    public static string? MadeWhole(string path, bool windows, bool directory)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!windows)
        {
            return path.StartsWith('/') ? "/" + string.Join('/', PartsBelow(path, windows: false)) : null;
        }

        return WholeOnWindows(path, directory) is (var whole, Another: false) ? whole : null;
    }

    /// <summary>
    /// <paramref name="path"/> with its parts as a system takes them - <c>.</c>, <c>..</c> and doubled separators gone,
    /// one separator between them - so two spellings of one path are one text: whole, as <see cref="MadeWhole"/> makes it;
    /// from no root, or on Windows from the root of whichever drive it is read on, from there as it is spelt, no directory
    /// or drive of this process put before it. One on Windows whose place no reader can be handed - on a device, from a
    /// drive's current directory, a form read as another place - is left as it is spelt, by one separator.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it, at either separator; else as Linux and macOS read it, at <c>/</c>.</param>
    public static string Tidied(string path, bool windows)
    {
        if (MadeWhole(path, windows, directory: false) is { } whole)
        {
            return whole;
        }

        if ((windows ? WindowsRoot(path) : string.Empty) is not { Length: <= 1 } root)
        {
            return path.Replace('/', '\\');
        }

        var separator = windows ? '\\' : '/';
        var (parts, climbs) = Folded(windows ? path.Split('/', '\\') : path.Split('/'), kept: 0);
        var names = string.Join(separator, root.Length == 0 ? Enumerable.Repeat("..", climbs).Concat(parts) : parts);

        return root.Length == 0 ? names : separator + names;
    }

    /// <summary>
    /// Why <paramref name="path"/> is made whole by no reader where <see cref="MadeWhole"/> makes none of it, in the words
    /// every refusal of such a place says: it is no whole path, read from wherever each program reading it starts; it is in
    /// a form Windows reads as another place (<see cref="ReadAsAnother"/>); or it is on a device that is no drive and no
    /// share, whose place its text cannot tell. The one reading of why, for a place the user keeps credentials in and a
    /// place git names alike.
    /// </summary>
    /// <param name="path">The path as it is spelt, one <see cref="MadeWhole"/> makes none of.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    public static string WhyNotWhole(string path, bool windows, bool directory)
    {
        ArgumentNullException.ThrowIfNull(path);

        return !IsAbsolute(path, windows) ? "which is no whole path, read from wherever each program reading it starts"
            : ReadAsAnother(path, windows, directory) ? "which Windows reads as another place wherever it is read whole"
            : "on a device that is no drive and no share, whose place its text cannot tell";
    }

    /// <summary>
    /// Where a remedy says to put a place no reader can tell, in the words of the system it is read on - the one owner of
    /// them, for every such remedy: on Windows one on a drive or a share whose names Windows keeps as they are spelt - the
    /// two reasons there are a place Windows reads as another and one on a device (<see cref="WhyNotWhole"/>) - and on Linux
    /// and macOS, where the one reason is no whole path, one a whole path names.
    /// </summary>
    /// <param name="windows">Whether the place is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="directory">
    /// Whether the remedy speaks of a directory to move the place to, as one for a place git printed does; else of the whole
    /// path a variable or a value is set to.
    /// </param>
    public static string WholePlace(bool windows, bool directory)
        => (windows, directory) switch
        {
            (true, _) => $"{(directory ? "a directory" : "a whole path")} on a drive or a share whose names Windows keeps as they are spelt",
            (false, true) => "a directory a whole path names",
            (false, false) => "a whole path",
        };

    /// <summary>
    /// Every place <paramref name="path"/> may be read as, made whole: the one <see cref="MadeWhole"/> makes where it makes
    /// one; where it is a form Windows reads as another place (<see cref="ReadAsAnother"/>), both - its names as they are
    /// spelt, as a program joining a name to it reaches them (<c>C:\w\feat </c>), and that text as Windows reads it whole
    /// (<c>C:\w\feat</c>); null where no reading of it can be told - no whole path, read from wherever each program reading
    /// it starts, or one on a device that is no drive and no share. What a check of whether a place no reader can tell lies
    /// inside another asks: outside under every reading is outside.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    public static IReadOnlyList<string>? Readings(string path, bool windows, bool directory)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (MadeWhole(path, windows, directory) is { } whole)
        {
            return [whole];
        }

        return windows && WholeOnWindows(path, directory) is (var spelt, Another: true) && MadeWhole(spelt, windows: true, directory: false) is { } read
            ? [.. new[] { spelt, read }.Distinct(StringComparer.Ordinal)]
            : null;
    }

    /// <summary>What a refusal of a place no reader can tell says follows where its caller says nothing more (<see cref="Untold"/>).</summary>
    public const string NoPlaceTold = "no place of it can be told";

    /// <summary>
    /// <paramref name="path"/> made whole as <see cref="MadeWhole"/> makes it, or - where that reading makes none of it - why
    /// in <see cref="WhyNotWhole"/>'s words: the one reading of a place that is refused where it is none, every caller
    /// handing its refusal one shape (<see cref="Untold"/>) and saying only what names the place and what follows.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is made whole as Windows makes one; else as Linux and macOS do.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    /// <param name="whole">The place made whole; null where none is.</param>
    /// <param name="why">Why no reader can tell it; null where it is whole.</param>
    public static bool TryMadeWhole(
        string path,
        bool windows,
        bool directory,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? whole,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? why)
    {
        whole = MadeWhole(path, windows, directory);
        why = whole is null ? WhyNotWhole(path, windows, directory) : null;

        return whole is not null;
    }

    /// <summary>
    /// What every refusal of a place no reader can tell says, in one shape: <paramref name="named"/> - what names the place,
    /// and the place as it is spelt - then <paramref name="why"/> (<see cref="TryMadeWhole"/>), then what no one can do
    /// therefore (<paramref name="so"/>).
    /// </summary>
    /// <param name="named">What names the place, and how: <c>git answered 'x' for the top of the work tree of 'y'</c>.</param>
    /// <param name="why">Why no reader can tell it, in <see cref="WhyNotWhole"/>'s words.</param>
    /// <param name="so">What no one can do therefore; <see cref="NoPlaceTold"/> where the caller says nothing more.</param>
    public static string Untold(string named, string why, string so = NoPlaceTold) => $"{named}, {why}, so {so}";

    /// <summary>
    /// Whether the system <paramref name="windows"/> says reads <paramref name="path"/>, made whole, as another place than
    /// the one it names wherever a reader is handed it (<see cref="MadeWhole"/>): never Linux or macOS, which keep every name
    /// as it is spelt; Windows where it reads its names from a root - a drive or a share, a device's prefix naming either,
    /// the home (<c>~/</c>), or the root of whichever drive it is read on (<c>\x</c>, <c>/x</c>) - and either its last name
    /// made whole ends in a dot or a space, kept by the separator after it, which a whole path is never handed with, so
    /// every reader trims it to the place above (<c>~/.../</c>, <c>C:\ \</c>, <c>/ /</c>, <c>C:\x\gh \</c>: the home, the
    /// drive, the drive it is read on, <c>C:\x\gh</c>) - a directory's (<paramref name="directory"/>) by the separator
    /// every program reading what it holds adds after it (<see cref="NamesOnWindows"/>), so <c>C:\x\gh </c> is one too -
    /// or it is spelt by <c>\\?\</c> or <c>\??\</c>, by which Windows reads every name as it is spelt, and a name after
    /// that is one Windows reads otherwise without it - trimmed, a <c>.</c> or a <c>..</c>, or holding a <c>/</c>
    /// (<c>\\?\C:\x.</c> names the directory <c>x.</c>, <c>C:\x.</c> names <c>x</c>). The one test of a form Windows
    /// reads as another place: no reader is handed one, and every door that reads a place refuses one.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it.</param>
    /// <param name="directory">Whether it names a directory, which programs join names to; else a file, opened as it is spelt.</param>
    public static bool ReadAsAnother(string path, bool windows, bool directory)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!windows)
        {
            return false;
        }

        // From the home, or from the root of whichever drive it is read on, its names are read as below any root.
        var below = IsHomeRelative(path) ? 2 : WindowsRoot(path) is { Length: 1 } ? 1 : -1;

        return below >= 0
            ? Changes(NamesOnWindows(path[below..], directory))
            : WholeOnWindows(path, directory) is { Another: true };
    }

    /// <summary>
    /// The names of <paramref name="below"/>, a path below its root, as Windows takes them (<see cref="PartsBelow"/>); a
    /// directory's (<paramref name="directory"/>) as every program that reads what it holds reaches them, the separator it
    /// joins a name with after the last, which Windows then reads as it reads an inner name: <c>gh.</c> is <c>gh</c>, and
    /// <c>gh </c> and <c>gh..</c> keep their dots and spaces.
    /// </summary>
    private static List<string> NamesOnWindows(string below, bool directory)
        => PartsBelow(directory ? below + '\\' : below, windows: true);

    /// <summary>
    /// <paramref name="path"/> made whole as Windows makes it (<see cref="MadeWhole"/>), and whether Windows reads that as
    /// another place than the one it names (<see cref="ReadAsAnother"/>); null where it is not whole there. Spelt by
    /// <c>\\?\</c> or <c>\??\</c>, its names are as they are spelt, as Windows reads each by that prefix and a program
    /// joining a name to it reaches them (<c>\\?\C:\w\x.</c> is <c>C:\w\x.</c>); by no prefix or another, as Windows
    /// takes them (<see cref="NamesOnWindows"/>).
    /// </summary>
    private static (string Whole, bool Another)? WholeOnWindows(string path, bool directory)
    {
        if (WindowsUndeviced(path) is not { } plain || WindowsRoot(plain) is not { } root)
        {
            return null;
        }

        // A drive by a device's prefix is read from its root, never from a current directory on it: \\.\C: is C:\.
        var drive = NamesADrive(root) && (root.Length == 3 || (root.Length == plain.Length && !ReferenceEquals(plain, path)));

        if (!NamesAShare(plain) && !drive)
        {
            return null;
        }

        var below = plain[root.Length..];
        var parts = NamesOnWindows(below, directory);
        var whole = drive ? root[..2] + '\\' : root.Replace('/', '\\');

        // By \\?\ or \??\ Windows reads every name as it is spelt - as .NET does - and a '/' as part of a name; by any other
        // prefix it tidies the path as one with none.
        var verbatim = path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\??\", StringComparison.Ordinal);
        var spelt = verbatim ? below.Split('\\', StringSplitOptions.RemoveEmptyEntries) : null;
        var another = Changes(parts) || (spelt is not null && (path.AsSpan(4).Contains('/') || !parts.SequenceEqual(spelt, StringComparer.Ordinal)));
        IReadOnlyList<string> names = spelt is null ? parts : spelt;

        return (names.Count == 0 ? whole : whole.TrimEnd('\\') + '\\' + string.Join('\\', names), another);
    }

    /// <summary>
    /// Whether <paramref name="parts"/>, what Windows makes of a path's names (<see cref="PartsBelow"/>), change when Windows
    /// reads them again, as every reader handed them whole does: where the last ends in a dot or a space, which only a
    /// separator after it kept.
    /// </summary>
    private static bool Changes(List<string> parts)
        => !parts.SequenceEqual(PartsBelow(string.Join('\\', parts), windows: true), StringComparer.Ordinal);

    /// <summary>
    /// The directory <paramref name="path"/> is in, read from its root as this machine reads it (<see cref="Root"/>): the
    /// path before its last name and the separators before that, never shorter than its root - a drive's keeping its
    /// separator, <c>C:\</c>; null at a root itself - a share's by a device's prefix and <c>unc</c> in any case among them,
    /// and a root with separators alone after it - and where its text cannot place one. Read by the one reading of the place
    /// above a path (<see cref="AboveEnd"/>), which every walk of its names steps up by, never above where it began.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static string? DirectoryAbove(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Root(path) is { } root && AboveEnd(path, root.Length) is var end and >= 0 ? path[..end] : null;
    }

    /// <summary>
    /// Where the directory above <paramref name="path"/> ends in its text, its root <paramref name="root"/> characters long
    /// (<see cref="Root"/>): before its last name and the separators before that, as <see cref="Path.GetDirectoryName(string)"/>
    /// takes them off, read back from its end and never past its root; -1 at a root itself, and at a root with separators
    /// alone after it. The one reading of the place above a path - <see cref="DirectoryAbove"/>'s, and a walk's, a name at a
    /// time (<see cref="FileSystem.WalkedPath.Parent"/>) - which reads the last name and the separators before it alone, so
    /// a step up costs that name, however deep the path.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    /// <param name="root">How long its root is, as <see cref="Root"/> reads it.</param>
    internal static int AboveEnd(ReadOnlySpan<char> path, int root)
    {
        var at = path.Length;

        for (; at > root && !FileSystem.PathContainment.IsSeparator(path[at - 1]); at--)
        {
        }

        var named = at < path.Length;

        for (; at > root && FileSystem.PathContainment.IsSeparator(path[at - 1]); at--)
        {
        }

        // A root and separators alone is that root.
        return named || at > root ? at : -1;
    }

    /// <summary>
    /// Whether <paramref name="path"/> begins with a device's or the object manager's prefix, either separator -
    /// <c>\\?\</c>, <c>\\.\</c>, <c>\??\</c> - the name of what it names following it. The one test of a device's prefix:
    /// what such a path names, on a drive or a share or nowhere it can tell, is <see cref="WindowsUndeviced"/>'s to read.
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static bool HasWindowsDevicePrefix(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length >= 4 && IsSeparator(path[0]) && IsSeparator(path[3])
            && ((IsSeparator(path[1]) && path[2] is '?' or '.') || (path[1] == '?' && path[2] == '?'));
    }

    /// <summary>
    /// Whether <paramref name="path"/> begins with the prefix that turns Windows' reading of a path off - <c>\\?\</c> or
    /// <c>\??\</c>, by backslashes alone - so it reaches the file its text spells, a name ending in a dot or a space among
    /// it: Windows trims, joins and resolves nothing after it. A device's prefix by another separator, and <c>\\.\</c>, are
    /// read by Windows as any path is (<see cref="HasWindowsDevicePrefix"/>, the one test of a device's prefix).
    /// </summary>
    /// <param name="path">The path as it is spelt.</param>
    public static bool IsWindowsVerbatim(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length >= 4 && path[0] == '\\' && path[1] is '\\' or '?' && path[2] == '?' && path[3] == '\\';
    }

    /// <summary>Whether the prefix <paramref name="path"/> begins with (<see cref="HasWindowsDevicePrefix"/>) names a share: <c>UNC</c>, in any case, and a separator.</summary>
    private static bool NamesAShareByItsPrefix(string path)
        => path.Length >= 8 && path.AsSpan(4, 3).Equals("UNC", StringComparison.OrdinalIgnoreCase) && IsSeparator(path[7]);

    /// <summary>The name of what the prefix <paramref name="path"/> begins with (<see cref="HasWindowsDevicePrefix"/>) names: up to the next separator, or the end.</summary>
    private static ReadOnlySpan<char> DeviceName(string path)
    {
        var name = path.AsSpan(4);
        var end = name.IndexOfAny('\\', '/');

        return end < 0 ? name : name[..end];
    }

    /// <summary>Whether <paramref name="name"/>, a device's, is a drive's: a letter and a colon alone.</summary>
    private static bool IsDriveName(ReadOnlySpan<char> name) => name.Length == 2 && char.IsAsciiLetter(name[0]) && name[1] == ':';

    /// <summary>Whether <paramref name="name"/>, a device's, is a volume's by its number: <c>Volume</c>, in any case, and the number in braces.</summary>
    private static bool IsVolumeName(ReadOnlySpan<char> name)
        => name.StartsWith("Volume", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[6..], "B", out _);

    /// <summary>Where a share's root ends in <paramref name="path"/>: at the separator after its share's name, which <paramref name="from"/> is where its machine's begins, or at the end.</summary>
    private static int ShareEnd(string path, int from)
    {
        var separators = 0;

        for (var at = from; at < path.Length; at++)
        {
            if (IsSeparator(path[at]) && ++separators == 2)
            {
                return at;
            }
        }

        return path.Length;
    }

    /// <summary>Whether <paramref name="character"/> separates the names of a Windows path: either slash.</summary>
    private static bool IsSeparator(char character) => character is '\\' or '/';

    /// <summary>
    /// Where <paramref name="path"/>, read in the form its own text is written in, is strictly inside
    /// <paramref name="root"/>, read the same way: its parts below the root's, <c>.</c> and <c>..</c> resolved, joined by
    /// <c>/</c> - the one spelling of a place in the tree on every machine - or <see langword="null"/> where it is not
    /// strictly inside. The answer every machine gives for the same texts, whichever form each is written in and whichever
    /// machine reads them, so a path a tool wrote on one system and read on another is never placed by the reader's own
    /// rules. A relative path is read against <paramref name="from"/>, the directory the tool that wrote it ran in, where
    /// one is given - so <c>../../src/a.c</c> a compiler wrote in the build directory is the tree's <c>src/a.c</c> - and
    /// against the root where none is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A relative path read against the root is inside it unless its parts climb out. A rooted one is inside only where it
    /// is of the root's own form - Windows' (a drive and a separator, or a share; either slash separates, and names are
    /// compared ignoring case, as Windows compares them) or the POSIX form (a leading <c>/</c>; <c>/</c> alone separates,
    /// and names are compared exactly) - and its parts, once <c>.</c> and <c>..</c> are resolved, begin with every part of
    /// the root's and go on. Two forms name no place in common: a Windows path is never inside a POSIX root, nor the other
    /// way.
    /// </para>
    /// <para>
    /// A <c>file:</c> URI is read as the path it names, its escapes decoded; a URI of any other scheme - <c>dart:core</c>,
    /// <c>node:internal/...</c>, <c>package:</c> - names no place on a disk, and is inside nothing. Where the place cannot
    /// be told from the text - a drive-relative <c>C:tools</c>, a root-relative <c>\src</c> with no drive, one from a root
    /// its text cannot place (<see cref="WindowsRoot"/>, <c>\\?\GLOBALROOT\...</c>) - it is not inside: what cannot be
    /// told is never said to be.
    /// </para>
    /// </remarks>
    /// <param name="root">The directory, as the machine that holds it writes it; null where no rooted place is known to be the tree's, so only a relative path read against the root is inside it.</param>
    /// <param name="path">The path, as whatever wrote it wrote it.</param>
    /// <param name="from">The directory a relative path is read from, as the machine that holds it writes it; <see langword="null"/> for the root.</param>
    public static string? RelativeAsWritten(string? root, string path, string? from = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (AsAPath(path) is not { } named || named.Length == 0)
        {
            return null;
        }

        if (!IsRootedOnAnyPlatform(named))
        {
            if (from is null)
            {
                return Resolved(named, windows: true, relative: true) is { Count: > 0 } parts ? string.Join('/', parts) : null;
            }

            // Joined by its text, the directory's own form deciding how the whole is parted: a drive or a share parts at
            // either slash, a leading '/' at '/' alone.
            named = $"{from.TrimEnd('/', '\\')}/{named}";

            if (!IsRootedOnAnyPlatform(named))
            {
                return null;
            }
        }

        var form = FormOf(named);

        if (root is null || form is null || form != FormOf(root))
        {
            return null;
        }

        var windows = form == PathForm.Windows;

        if (Resolved(root, windows, relative: false) is not { } rootParts || Resolved(named, windows, relative: false) is not { } below || below.Count <= rootParts.Count)
        {
            return null;
        }

        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        return rootParts.Select((part, at) => string.Equals(part, below[at], comparison)).All(same => same)
            ? string.Join('/', below.Skip(rootParts.Count))
            : null;
    }

    /// <summary>
    /// The directory a rooted <paramref name="path"/> lies under whose last parts are <paramref name="tail"/>, read in the
    /// form the path's own text is written in and its names compared as that form compares them - the first such along the
    /// path, written as the path writes it; null where the path is relative, is of no form its text tells, or holds no such
    /// directory with anything below it. How a place a machine names by a convention of its own - a CI runner's workspace,
    /// <c>&lt;work&gt;/&lt;repository&gt;/&lt;repository&gt;</c> - is found in a path it wrote.
    /// </summary>
    /// <param name="path">The path, as whatever wrote it wrote it.</param>
    /// <param name="tail">The names the directory's path ends with, in order.</param>
    public static string? DirectoryEndingAsWritten(string path, IReadOnlyList<string> tail)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(tail);

        if (tail.Count == 0 || AsAPath(path) is not { } named || !IsRootedOnAnyPlatform(named) || FormOf(named) is not { } form)
        {
            return null;
        }

        var windows = form == PathForm.Windows;
        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // Each part with where it ends in the text, so the directory is given back as the path spells it.
        var parts = new List<(string Name, int End)>();
        var begins = 0;

        for (var at = 0; at <= named.Length; at++)
        {
            if (at == named.Length || named[at] == '/' || windows && named[at] == '\\')
            {
                if (at > begins)
                {
                    parts.Add((named[begins..at], at));
                }

                begins = at + 1;
            }
        }

        for (var first = 0; first + tail.Count < parts.Count; first++)
        {
            if (tail.Select((name, at) => string.Equals(name, parts[first + at].Name, comparison)).All(same => same))
            {
                return named[..parts[first + tail.Count - 1].End];
            }
        }

        return null;
    }

    /// <summary>The two forms a rooted path is written in.</summary>
    private enum PathForm
    {
        /// <summary>A drive and a separator, or a share.</summary>
        Windows,

        /// <summary>A leading <c>/</c>.</summary>
        Posix,
    }

    /// <summary>
    /// The form a rooted path is written in, or <see langword="null"/> where its place cannot be told from its text: a
    /// drive with no separator after it, or a single backslash with no drive before it.
    /// </summary>
    private static PathForm? FormOf(string path)
        => IsWindowsAbsolute(path) ? PathForm.Windows
            : path.StartsWith('/') ? PathForm.Posix
            : null;

    /// <summary>
    /// The path <paramref name="text"/> names: itself where it is no URI, the path a <c>file:</c> URI names, its escapes
    /// decoded and a drive's form the same read on every machine, or <see langword="null"/> for a URI of another scheme -
    /// a scheme being two or more of a URI scheme's characters before a colon that begins the text, so a drive's letter is
    /// never read as one. The one reading of a file URI: a results file's, a stack frame's.
    /// </summary>
    /// <param name="text">The path or URI, as whatever wrote it wrote it.</param>
    public static string? AsAPath(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var colon = text.IndexOf(':', StringComparison.Ordinal);

        if (colon < 2 || !char.IsAsciiLetter(text[0]) || text.AsSpan(0, colon).ContainsAnyExcept(SchemeCharacters))
        {
            return text;
        }

        if (!text.AsSpan(0, colon).Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // file:///C:/x and file:/C:/x name C:/x; file:///home/x and file:/home/x name /home/x; file://server/share/x names
        // the share.
        var named = Uri.UnescapeDataString(text[(colon + 1)..]);

        if (named.StartsWith("///", StringComparison.Ordinal))
        {
            named = named[2..];
        }

        return named.Length >= 3 && named[0] == '/' && NamesADrive(named[1..]) ? named[1..] : named;
    }

    /// <summary>The characters a URI's scheme is written in, past its first letter.</summary>
    private static readonly System.Buffers.SearchValues<char> SchemeCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+-.");

    /// <summary>
    /// The parts of <paramref name="path"/>, <c>.</c> and empty ones dropped and each <c>..</c> taking the part before it
    /// away - at a rooted path's root, its drive or its share's server and share, as every form reads it, taking nothing
    /// (Windows' root in any spelling as <see cref="WindowsRoot"/> reads it, a device's prefix and all) -
    /// or <see langword="null"/> where a relative path's parts climb out of where it starts, or a Windows path's root is
    /// one its text cannot place. Windows' form, and a relative path whose form its text cannot tell, are parted at either
    /// slash; the POSIX form at <c>/</c> alone.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="windows">Whether it is parted as Windows parts it.</param>
    /// <param name="relative">Whether it is relative to where it starts, which no <c>..</c> may climb out of.</param>
    private static List<string>? Resolved(string path, bool windows, bool relative)
    {
        if ((!windows || relative ? string.Empty : WindowsRoot(path)) is not { } root)
        {
            return null;
        }

        // The root's parts the walk keeps: a device prefix's '.' is none of them.
        var kept = root.Split('/', '\\').Count(part => part is not ("" or "." or ".."));

        return Walked(windows ? path.Split('/', '\\') : path.Split('/'), kept, relative);
    }

    /// <summary>
    /// <paramref name="names"/>, a path's parts in order, <c>.</c> and empty ones dropped and each <c>..</c> taking the part
    /// before it away, never one of the first <paramref name="kept"/> - its root's - or <see langword="null"/> where a
    /// <c>..</c> finds nothing to take and the path is <paramref name="relative"/>, so climbs out of where it starts; one that
    /// is not stays at its root (<see cref="Folded"/>).
    /// </summary>
    private static List<string>? Walked(string[] names, int kept, bool relative)
    {
        var (parts, climbs) = Folded(names, kept);

        return relative && climbs > 0 ? null : parts;
    }

    /// <summary>
    /// <paramref name="names"/>, a path's parts in order, <c>.</c> and empty ones dropped and each <c>..</c> taking the part
    /// before it away, never one of the first <paramref name="kept"/> - its root's; and how many <c>..</c> found nothing to
    /// take, so climb out of where the parts start. The one reading of a path's <c>.</c> and <c>..</c> parts.
    /// </summary>
    private static (List<string> Parts, int Climbs) Folded(string[] names, int kept)
    {
        var parts = new List<string>();
        var climbs = 0;

        foreach (var part in names)
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part != "..")
            {
                parts.Add(part);
            }
            else if (parts.Count > kept)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                climbs++;
            }
        }

        return (parts, climbs);
    }

    /// <summary>
    /// What a symbolic link Windows keeps says from where it is (<c>SYMLINK_FLAG_RELATIVE</c>), read as Windows follows it
    /// from the directory the link is in: whether it starts at the root that directory is on - a separator first, a path
    /// from the root of no drive - and, read at either separator by the one reading of a path's <c>.</c> and <c>..</c>
    /// parts (<see cref="Folded"/>), its names below where it starts, and how many of its <c>..</c> climb above it, each
    /// taking a name off the link's directory, never past its root. Windows takes a <c>..</c> off with the name before it,
    /// whatever that name leads to, so nothing is asked of where the names lead to read this.
    /// </summary>
    /// <param name="said">What the link says, names alone: neither whole nor a drive's place by its own directory, as
    /// <see cref="IsWindowsAbsolute"/> and a colon tell.</param>
    public static (bool FromRoot, IReadOnlyList<string> Names, int Climbs) WindowsLinkSays(string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        var (names, climbs) = Folded(said.Split('/', '\\'), kept: 0);

        return (said.Length > 0 && said[0] is '/' or '\\', names, climbs);
    }

    /// <summary>
    /// <paramref name="name"/> without the dots and spaces at its end, which Windows drops from the last name of a path it is
    /// handed (<c>npm.cmd. </c> is <c>npm.cmd</c>): the one spelling of that rule, for every reading of a name as Windows
    /// reaches it. Empty where that is all it is.
    /// </summary>
    /// <param name="name">A name, or a path by its last one.</param>
    public static string WindowsEndless(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.TrimEnd('.', ' ');
    }

    /// <summary>
    /// The parts of <paramref name="path"/> below where it starts as a system takes them making a whole path of its text:
    /// <c>.</c> and empty ones dropped and each <c>..</c> taking the part before it away, never past where it starts
    /// (<see cref="Walked"/>); and on Windows, read at either separator, its own tidying first and last - a part a separator
    /// follows that ends in one dot after anything but another loses that dot (<c>a.\b</c> is <c>a\b</c>, <c>a..\b</c>
    /// stays), and where no separator ends the path the last part left loses its trailing dots and spaces, none left where
    /// that is all it is (<c>x\...</c> and <c>x\. </c> are <c>x</c>, <c>x\...\</c> keeps it). The one reading of a path's
    /// parts every check of a root or a home asks (<see cref="StaysWhereItStarts"/>), every place is made whole by
    /// (<see cref="MadeWhole"/>) and a form Windows reads as another place is told by (<see cref="ReadAsAnother"/>).
    /// </summary>
    /// <param name="path">The path, from where it starts, as it is spelt.</param>
    /// <param name="windows">Whether it is read as Windows reads it; else as Linux and macOS read it, at <c>/</c>.</param>
    private static List<string> PartsBelow(string path, bool windows)
    {
        if (!windows)
        {
            return Walked(path.Split('/'), kept: 0, relative: false)!;
        }

        var names = path.Split('/', '\\');

        for (var at = 0; at < names.Length - 1; at++)
        {
            if (names[at] is [.., not '.', '.'])
            {
                names[at] = names[at][..^1];
            }
        }

        var parts = Walked(names, kept: 0, relative: false)!;

        if (names[^1].Length > 0 && parts.Count > 0)
        {
            var last = WindowsEndless(parts[^1]);

            if (last.Length > 0)
            {
                parts[^1] = last;
            }
            else
            {
                parts.RemoveAt(parts.Count - 1);
            }
        }

        return parts;
    }
}
