using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Execution;

/// <summary>
/// The one way a path that something else than this tool spelt - a file of a tree or its build, or what a build tool says
/// of one - is made whole: so one that can name no file says so, and never ends what reads it. Two that are whole are
/// compared here by what they say alone (<see cref="Holds"/>, <see cref="Relative"/>), where making one whole again would
/// ask what this does not.
/// </summary>
/// <remarks>
/// Where the tool acts for isolated work (<see cref="PhaseIsolation"/>), a path on another machine, by a name that says
/// which, names nothing either, unless what it is from is on that machine too. Windows asks a machine for a short name's
/// long one as it makes such a path whole, and hands it who asks. Nor does a device. What names something is made whole by
/// what it says alone then (<see cref="ByName"/>): where a link on the way leads is not known yet.
/// </remarks>
internal static class SpeltPath
{
    /// <summary>What the path of a device starts with, as long in each way that Windows takes it.</summary>
    private const string DevicePrefix = @"\\?\";

    /// <summary>What every short name that Windows makes has in it.</summary>
    private const char ShortNameMark = '~';

    /// <summary><paramref name="path"/> from <paramref name="directory"/>, whole; <see langword="null"/> where it names nothing.</summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory, whole; <see langword="null"/> where there is none, which leaves it naming nothing.</param>
    public static string? Whole(string? path, string? directory)
    {
        if (path is null || directory is null || IsElsewhere(path, directory))
        {
            return null;
        }

        try
        {
            // Asked of it whole too: a name alone can say a device.
            var whole = Path.TrimEndingDirectorySeparator(PhaseIsolation.Current is null ? Path.GetFullPath(path, directory) : ByName(path, directory));

            return IsElsewhere(whole, directory) ? null : whole;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// <paramref name="path"/> whole by what it says alone, a short name left as it is. Windows is asked for the long name of
    /// one by what makes a path whole otherwise, and follows every link on the way to it: to another machine, or to a place
    /// that whoever spelt it is shown nothing of.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory it is from, whole; null for the one this process is in.</param>
    /// <exception cref="ArgumentException">It can be no path.</exception>
    /// <exception cref="IOException">It is too long to be one.</exception>
    public static string ByName(string path, string? directory = null)
    {
        var from = directory ?? Environment.CurrentDirectory;

        if (!path.Contains(ShortNameMark) && !from.Contains(ShortNameMark))
        {
            return Path.GetFullPath(path, from);
        }

        // Only a name with the mark is asked about, so each is made whole with another in its place that none of them has.
        var said = new HashSet<char>(path + from);
        var standIn = Enumerable.Range('\u0100', '\uD7FF' - '\u0100').Select(one => (char)one).FirstOrDefault(one => !said.Contains(one));

        return standIn == default
            ? throw new PathTooLongException($"A path that says {said.Count} different characters is too long to be one.")
            : Path.GetFullPath(path.Replace(ShortNameMark, standIn), from.Replace(ShortNameMark, standIn)).Replace(standIn, ShortNameMark);
    }

    /// <summary><see cref="Whole"/>, where one that names nothing leaves what is read unknown.</summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="directory">The directory, whole.</param>
    /// <exception cref="IOException">It names nothing.</exception>
    public static string WholeOrThrow(string? path, string directory)
        => Whole(path, directory) ?? throw new IOException($"what is named from '{directory}' can be no file");

    /// <summary>Whether <paramref name="path"/> is <paramref name="directory"/> or in it, by what each says alone.</summary>
    /// <param name="directory">The directory, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="path">The path, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="comparison">How paths are compared where they are.</param>
    public static bool Holds(string directory, string path, StringComparison comparison)
        => string.Equals(directory, path, comparison) || PathContainment.IsBelow(directory, path, comparison);

    /// <summary>
    /// <paramref name="path"/> from <paramref name="directory"/>, by what each says alone, as
    /// <see cref="Path.GetRelativePath(string, string)"/> says it: <c>.</c> where they are the same, and itself where they
    /// are on different drives or machines.
    /// </summary>
    /// <param name="directory">The directory, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="path">The path, whole, as <see cref="Whole"/> makes one.</param>
    /// <param name="comparison">How paths are compared where they are.</param>
    public static string Relative(string directory, string path, StringComparison comparison)
    {
        if (!string.Equals(Path.GetPathRoot(directory), Path.GetPathRoot(path), comparison))
        {
            return path;
        }

        var from = Names(directory);
        var to = Names(path);
        var shared = 0;

        while (shared < from.Length && shared < to.Length && string.Equals(from[shared], to[shared], comparison))
        {
            shared++;
        }

        string[] names = [.. Enumerable.Repeat("..", from.Length - shared), .. to[shared..]];

        return names.Length == 0 ? "." : string.Join(Path.DirectorySeparatorChar, names);

        static string[] Names(string whole)
            => whole[Path.GetPathRoot(whole)!.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The share of another machine, or the device, that <paramref name="path"/> starts with, as Windows spells one;
    /// <see langword="null"/> where it starts with none, as each does on another system, where its root is <c>/</c>.
    /// </summary>
    /// <remarks>
    /// Windows takes either separator, and more than one way to say a share: each that it takes for one is that share here,
    /// as a path from it is. Any other device is what it is called, even one through which a share can be reached.
    /// </remarks>
    /// <param name="path">The path, as it is spelt.</param>
    public static string? Machine(string path)
        => Path.GetPathRoot(path.Replace('/', '\\')) is { Length: > 2 } root && root[0] == '\\'
            ? root.IndexOf(@"\UNC\", StringComparison.Ordinal) == DevicePrefix.Length - 1 ? @"\\" + root[(DevicePrefix.Length + @"UNC\".Length)..] : root
            : null;

    /// <summary>
    /// Whether <paramref name="path"/>, which isolated work can have spelt, is on another machine than
    /// <paramref name="directory"/>, or a device.
    /// </summary>
    private static bool IsElsewhere(string path, string directory)
        => PhaseIsolation.Current is not null && Machine(path) is { } machine && !string.Equals(machine, Machine(directory), StringComparison.OrdinalIgnoreCase);
}
