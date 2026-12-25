namespace DssHarness.Core.FileSystem;

/// <summary>
/// Where the system opens a path handed it as it stands (<see cref="IFileSystem.Opened"/>), and each directory it looks a
/// name of the path up in on the way there - a name a link says among them - with no link on the way to it, in the order
/// the walk looks, each time it looks: the places whose names decide where the path leads, so one whose names may change
/// may move it. Each is kept as the walk reached it (<see cref="WalkedPath"/>), a name below the place above, its text made
/// only where it is said - never a string a directory.
/// </summary>
public sealed class OpenedPath
{
    /// <summary>Where a path opened as it stands leads, and each directory a name of it is looked up in on the way.</summary>
    /// <param name="path">Where, with no link on the way.</param>
    /// <param name="lookedIn">Each directory a name of it is looked up in on the way, as the walk reached it, each time one is, in order.</param>
    internal OpenedPath(string path, IReadOnlyList<WalkedPath> lookedIn)
    {
        Path = path;
        LookedIn = lookedIn;
    }

    /// <summary>Where, with no link on the way.</summary>
    public string Path { get; }

    /// <summary>Each directory a name of it is looked up in on the way, as the walk reached it, each time one is, in order.</summary>
    internal IReadOnlyList<WalkedPath> LookedIn { get; }

    /// <summary>
    /// What a walk of a path opened as it stands says (<see cref="HeldLinkWalk.Opened"/>): <paramref name="walk"/> run with
    /// what it tells each directory it looks a name up in to, kept in order as the walk reached it.
    /// </summary>
    /// <param name="walk">Walks the path, telling each directory it looks a name up in, and answers where it leads.</param>
    internal static OpenedPath Walked(Func<Action<WalkedPath>, string> walk)
    {
        ArgumentNullException.ThrowIfNull(walk);

        var lookedIn = new List<WalkedPath>();
        var path = walk(lookedIn.Add);

        return new OpenedPath(path, lookedIn);
    }
}
