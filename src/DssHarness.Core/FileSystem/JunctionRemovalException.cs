namespace DssHarness.Core.FileSystem;

/// <summary>
/// A directory junction that could not be removed as a link, or a directory a mounted volume is on, which no removal goes
/// into (<see cref="Mounted"/>) - and the junctions that were removed before it.
/// </summary>
public sealed class JunctionRemovalException : IOException
{
    /// <summary>A directory junction that could not be removed as a link.</summary>
    /// <param name="path">The junction that could not be removed.</param>
    /// <param name="reason">Why, as Windows said it.</param>
    /// <param name="removed">The junctions removed before it, as links; what each led to is untouched.</param>
    public JunctionRemovalException(string path, string reason, IReadOnlyList<string> removed)
        : this(path, reason, removed, isMount: false, $"'{path}' could not be removed as a link: {reason}")
    {
    }

    private JunctionRemovalException(string path, string reason, IReadOnlyList<string> removed, bool isMount, string message)
        : base(message)
    {
        Path = path;
        Reason = reason;
        Removed = removed;
        IsMount = isMount;
    }

    /// <summary>
    /// The refusal of <paramref name="path"/>, a directory a mounted volume is on: never gone into, nor removed - removed,
    /// everything on that volume would go, and it is never unmounted here. Said as the mounted volume it is, never as a
    /// link: the one wording of that refusal on every system (<see cref="HeldDirectory.MountedThere"/>).
    /// </summary>
    /// <param name="path">The directory.</param>
    /// <param name="removed">The junctions removed before it, as links; what each led to is untouched.</param>
    public static JunctionRemovalException Mounted(string path, IReadOnlyList<string> removed)
        => new(path, HeldDirectory.MountedThere, removed, isMount: true, $"'{path}' is never gone into: {HeldDirectory.MountedThere}");

    /// <summary>The junction that could not be removed, or the directory the volume is mounted on.</summary>
    public string Path { get; }

    /// <summary>Why, as Windows said it, or <see cref="HeldDirectory.MountedThere"/>.</summary>
    public string Reason { get; }

    /// <summary>The junctions removed before it, as links; what each led to is untouched.</summary>
    public IReadOnlyList<string> Removed { get; }

    /// <summary>Whether a mounted volume is what stopped it (<see cref="Mounted"/>), rather than a junction that would not go.</summary>
    public bool IsMount { get; }
}
