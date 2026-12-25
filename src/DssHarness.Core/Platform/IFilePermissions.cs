namespace DssHarness.Core.Platform;

/// <summary>
/// File permission questions whose answers genuinely differ by platform: Unix
/// expresses them as mode bits, Windows as access lists and file extensions.
/// </summary>
public interface IFilePermissions
{
    /// <summary>
    /// Makes <paramref name="path"/> readable and writable only by the current user.
    /// SSH refuses to use a private key that anyone else can read.
    /// </summary>
    void ProtectSecret(string path);

    /// <summary>
    /// Whether the platform keeps with a file whether it can be run, as git does with a file it holds: on Unix its execute
    /// bits. Never on Windows, where a file's name decides it, so nothing of it is read, compared or recorded there.
    /// </summary>
    bool KeepsExecutable { get; }

    /// <summary>
    /// Whether <paramref name="path"/> is a file this platform would run. On Unix a file
    /// without an execute bit is not a program however it is named; on Windows that is
    /// decided by extension, which the caller has already applied.
    /// </summary>
    bool IsExecutable(string path);

    /// <summary>
    /// Whether git records the file at <paramref name="path"/> as one that can be run: on Unix by its owner's execute bit alone,
    /// where <see cref="IsExecutable"/>, which asks whether anyone may run it, takes any. A file one of the two would run and
    /// the other not is ordinary. Never on Windows.
    /// </summary>
    /// <param name="path">The file.</param>
    bool IsRecordedExecutable(string path);

    /// <summary>
    /// Makes the file at <paramref name="path"/> one that can be run, or one that cannot, where the platform keeps that
    /// with the file: on Unix its execute bits, set for whoever may read it, or cleared for everyone. On Windows nothing
    /// is changed, since what runs there is decided by a file's name.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="executable">Whether it is to be one that can be run.</param>
    void SetExecutable(string path, bool executable);

    /// <summary>
    /// Marks the file at <paramref name="path"/> as one no one writes, as the platform keeps that with a file: on Unix every
    /// write bit cleared, its other bits kept; on Windows its read-only attribute set. Its directory is left as it is, so
    /// whoever removes the directory removes the file, as this tool's own removal does (<see cref="FileSystem.IFileSystem.DeleteDirectory"/>).
    /// </summary>
    /// <param name="path">The file.</param>
    void SetReadOnly(string path);

    /// <summary>
    /// Gives the file at <paramref name="to"/> the mode of the one at <paramref name="from"/>, where one is there, as the
    /// platform keeps it with a file: on Unix its mode bits - a script's execute bit, a secret's owner alone. On Windows
    /// nothing is changed, since a file's access there is its directory's to give.
    /// </summary>
    /// <param name="from">The file whose mode is kept; nothing is done where none is there.</param>
    /// <param name="to">The file given it.</param>
    void CopyMode(string from, string to);

    /// <summary>
    /// Whether <paramref name="path"/> is a file no other user can open: the condition ssh sets for
    /// a private key, which it ignores otherwise. A file that does not exist is not private.
    /// </summary>
    bool IsPrivate(string path);

    /// <summary>
    /// Whether <paramref name="path"/> is a file another user can change. ssh checks this itself only for
    /// its default configuration file, and reads one passed with <c>-F</c> whatever its permissions; such a
    /// file is refused anyway, because whoever can change it can make ssh run any command as the current
    /// user. A file that does not exist is not.
    /// </summary>
    bool IsWritableByOthers(string path);
}
