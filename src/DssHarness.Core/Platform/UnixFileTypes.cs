namespace DssHarness.Core.Platform;

/// <summary>
/// The bits of a file's mode on Linux and macOS that say its type (<c>S_IFMT</c>), and each type they say, as POSIX writes
/// them and both systems number them alike, and how a refusal says each (<see cref="TypeOf"/>): the one table of them, read
/// by the calls a held directory and a file's standing are made through (<see cref="FileSystem.UnixHeld"/>,
/// <see cref="FileSystem.UnixFiles"/>), beside the one table of the error numbers those calls answer
/// (<see cref="UnixErrors"/>).
/// </summary>
internal static class UnixFileTypes
{
    /// <summary>S_IFMT: the bits of a mode that say a file's type.</summary>
    public const int TypeBits = 0xF000;

    /// <summary>S_IFIFO: a pipe, whose open waits for a writer.</summary>
    public const int PipeType = 0x1000;

    /// <summary>S_IFCHR: a character device.</summary>
    public const int CharacterDeviceType = 0x2000;

    /// <summary>S_IFDIR: a directory, which an open refuses rather than waits on.</summary>
    public const int DirectoryType = 0x4000;

    /// <summary>S_IFBLK: a block device.</summary>
    public const int BlockDeviceType = 0x6000;

    /// <summary>S_IFREG: a regular file.</summary>
    public const int RegularType = 0x8000;

    /// <summary>S_IFLNK: a symbolic link.</summary>
    public const int LinkType = 0xA000;

    /// <summary>S_IFSOCK: a socket.</summary>
    public const int SocketType = 0xC000;

    /// <summary>A file's type, by the type's bits of its mode (<see cref="TypeBits"/>), as a refusal says it.</summary>
    /// <param name="type">The type's bits.</param>
    public static string TypeOf(int type) => type switch
    {
        RegularType => "a regular file",
        DirectoryType => "a directory",
        PipeType => "a pipe",
        CharacterDeviceType => "a character device",
        BlockDeviceType => "a block device",
        LinkType => "a link",
        SocketType => "a socket",
        _ => "no regular file",
    };
}
