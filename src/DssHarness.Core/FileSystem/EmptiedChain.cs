namespace DssHarness.Core.FileSystem;

/// <summary>
/// What a walk removing a directory a deletion emptied took (<see cref="EmptyDirectories.RemoveEmptiedDirectories(IFileSystem, EmptiedChain)"/>):
/// the directory asked, then each parent it left holding nothing in turn - always one chain, so it is held as the one asked
/// and how many went, and no directory of it has its path made: whoever says them cuts each from its own spelling of the
/// one asked (<see cref="Sync.EmptiedDirectory.Chain"/>). One walk's: a chain walked once is never walked again, so its count
/// is that walk's alone.
/// </summary>
public sealed class EmptiedChain
{
    /// <summary>A walk from <paramref name="directory"/> below <paramref name="root"/>, nothing of it gone yet.</summary>
    /// <param name="root">The tree the walk never leaves, and never removes; taken as it is.</param>
    /// <param name="directory">Where it starts; nothing is removed where it is null or not below the tree (<see cref="HeldDirectory.IsBelow"/>).</param>
    public EmptiedChain(string root, string? directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        Root = root;
        Directory = directory;
    }

    /// <summary>The tree the walk never leaves, and never removes.</summary>
    public string Root { get; }

    /// <summary>Where the walk starts, as it was given.</summary>
    public string? Directory { get; }

    /// <summary>
    /// How many went: the one asked, then each parent above it in turn - so many as went before the walk failed, where it did,
    /// so whoever asked knows which went before the one it failed on.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>Whether a walk was begun on it.</summary>
    private bool _walked;

    /// <summary>One more went: the next above the last that did.</summary>
    internal void Went() => Count++;

    /// <summary>A walk begins on it: the one walk it is ever given.</summary>
    /// <exception cref="InvalidOperationException">It was walked already.</exception>
    internal void Begin()
    {
        if (_walked)
        {
            throw new InvalidOperationException($"The emptied chain from '{Directory}' was walked already: a chain is one walk's, its count that walk's alone.");
        }

        _walked = true;
    }
}
