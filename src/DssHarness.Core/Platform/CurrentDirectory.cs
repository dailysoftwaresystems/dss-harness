using DssHarness.Core.Results;

namespace DssHarness.Core.Platform;

/// <summary>
/// The one reader of the process's current directory: for a path a command line names relative to it, and for a check whether
/// this process stands somewhere. Read only where it decides - never for a path that is whole already, so one given whole is
/// held wherever the shell stands.
/// </summary>
public static class CurrentDirectory
{
    /// <summary>
    /// <paramref name="path"/>, which <paramref name="option"/> named, made whole: from the current directory, read through
    /// <paramref name="current"/> (<see cref="Read"/>), only where it is not whole already.
    /// </summary>
    /// <param name="path">The path, as the command line gave it.</param>
    /// <param name="current">Reads the process's current directory.</param>
    /// <param name="option">The option whose path it is, as the command line spells it.</param>
    /// <param name="unread">Where the current directory was needed and could not be read, why, in its code and words; otherwise <see langword="null"/>.</param>
    /// <returns>The path, whole; <see langword="null"/> where the current directory was needed and could not be read.</returns>
    /// <exception cref="ArgumentException">It can be no path.</exception>
    public static string? Whole(string path, Func<string> current, string option, out HarnessException? unread)
    {
        HarnessException? why = null;
        var from = From(path, () => Read(current, option, out why));
        unread = why;

        return from is null ? null : Path.GetFullPath(path, from);
    }

    /// <summary>
    /// The directory <paramref name="path"/> is made whole from: its own root where it is whole already, which changes nothing
    /// of it and reads nothing, and what <paramref name="current"/> gives otherwise.
    /// </summary>
    /// <param name="path">The path, as it is spelt.</param>
    /// <param name="current">Reads the process's current directory.</param>
    internal static string? From(string path, Func<string?> current)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(current);

        return Path.IsPathFullyQualified(path) ? Path.GetPathRoot(path) : current();
    }

    /// <summary>
    /// The process's current directory, for a check whether this process stands in a place, or where what it starts begins:
    /// <see langword="null"/> where it cannot be read - removed under the process standing in it, or closed to it - which is
    /// in no place that is there to check.
    /// </summary>
    /// <param name="current">Reads the process's current directory.</param>
    public static string? OrNone(Func<string> current)
    {
        ArgumentNullException.ThrowIfNull(current);

        try
        {
            return current();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The process's current directory, read through <paramref name="current"/> for a path <paramref name="option"/> named
    /// relative to it - asked only then, so a path given whole is held wherever the shell stands: the one owner of that read
    /// for every option a command line's path is made whole by. A shell standing in a directory since removed - whose current
    /// directory Linux and macOS cannot read - is a failure the harness met reading it, in the code its one owner gives
    /// (<see cref="KnownCauses.UnplacedInOtherWords"/>), saying to give the option a whole path.
    /// </summary>
    /// <param name="current">Reads the process's current directory.</param>
    /// <param name="option">The option whose path is made whole against it, as the command line spells it.</param>
    /// <param name="unread">Where it could not be read, why, in its code and words; otherwise <see langword="null"/>.</param>
    /// <returns>The current directory; <see langword="null"/> where it could not be read.</returns>
    public static string? Read(Func<string> current, string option, out HarnessException? unread)
    {
        ArgumentNullException.ThrowIfNull(current);
        unread = null;

        try
        {
            return current();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Nowhere to stand but where it is told: a failure the harness met reading it, in the code its one owner gives.
            unread = KnownCauses.UnplacedInOtherWords(ex, why => $"the current directory cannot be read ({why.TrimEnd('.')}); give a whole path with {option}.");
            return null;
        }
    }
}
