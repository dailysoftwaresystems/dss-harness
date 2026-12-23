namespace DssHarness.Core.Agents;

/// <summary>
/// The files an agent's work touched: each path once, and whether it was written. The one owner of a run's two lists of
/// them - every file it read or wrote (<see cref="AgentRunResult.Files"/>) and the ones it wrote alone
/// (<see cref="AgentRunResult.Written"/>) - for the calls of one launch, the launches of a client's run and those of a
/// walk alike, so a file written is in both, one only read never among the written, and a path read and written, or named
/// by several launches, in each list once.
/// </summary>
/// <remarks>The calls of one turn that read run together, so what they add is taken one at a time.</remarks>
internal sealed class AgentFilesTouched
{
    private readonly Lock _gate = new();

    // Each path by its own spelling, and whether the work wrote it: adding one is one look, however many there are.
    private readonly Dictionary<string, bool> _paths = new(StringComparer.Ordinal);

    /// <summary>Every file read or written, in ordinal order.</summary>
    public IReadOnlyList<string> All => Listed(writtenAlone: false);

    /// <summary>The files written alone, in ordinal order.</summary>
    public IReadOnlyList<string> Written => Listed(writtenAlone: true);

    /// <summary>Keeps a file read.</summary>
    /// <param name="path">The file or directory read.</param>
    public void Read(string path)
    {
        lock (_gate)
        {
            _paths.TryAdd(path, false);
        }
    }

    /// <summary>Keeps a file written, whether or not it was read before.</summary>
    /// <param name="path">The file written or removed, or the directory moved or removed whole.</param>
    public void Wrote(string path)
    {
        lock (_gate)
        {
            _paths[path] = true;
        }
    }

    /// <summary>Keeps what other work touched, as its own two lists say it.</summary>
    /// <param name="files">Every file it read or wrote.</param>
    /// <param name="written">Those it wrote.</param>
    public void Add(IReadOnlyList<string> files, IReadOnlyList<string> written)
    {
        foreach (var path in files)
        {
            Read(path);
        }

        foreach (var path in written)
        {
            Wrote(path);
        }
    }

    private string[] Listed(bool writtenAlone)
    {
        lock (_gate)
        {
            return [.. _paths.Where(path => path.Value || !writtenAlone).Select(path => path.Key).Order(StringComparer.Ordinal)];
        }
    }
}
