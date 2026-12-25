namespace DssHarness.Core.Codebase;

/// <summary>A tree as a change of it is linked: every path it holds, and the files asked for alone.</summary>
/// <param name="Paths">Each file's path with the implementation that read it: gone through only where the change moves how files it did not touch are read, or named.</param>
/// <param name="File">Reads the file at a path as the linker is given it, with its extract; null where the tree holds none.</param>
/// <param name="Root">Where the tree stands on the machine.</param>
internal sealed record LinkPatchTree(IEnumerable<KeyValuePair<string, string?>> Paths, Func<string, CodeGraphFile?> File, CodeGraphTreeRoot Root);

/// <summary>
/// What a change of a tree moved of what its link answers and keeps (<see cref="LinkPatcher"/>): by key, each whose value is
/// another now, with the value - none where there is none now - and no other.
/// </summary>
internal sealed class LinkPatch
{
    /// <summary>Each node that came, went or changed.</summary>
    public Dictionary<string, CodeGraphSymbol?> Nodes { get; } = new(StringComparer.Ordinal);

    /// <summary>Each edge that came, went or was made otherwise sure, by its place.</summary>
    public Dictionary<(string From, string To, string Kind, int Line), CodeEdge?> Edges { get; } = [];

    /// <summary>Each node whose count of references that named nothing moved: 0 where it has none now.</summary>
    public Dictionary<string, int> External { get; } = new(StringComparer.Ordinal);

    /// <summary>Each node whose signs moved: none where it has none now.</summary>
    public Dictionary<string, IReadOnlyList<string>> Signs { get; } = new(StringComparer.Ordinal);

    /// <summary>Each owner whose part (<see cref="LinkPart"/>) is another, one whose part came or is gone among them, in order.</summary>
    public IReadOnlyList<LinkOwner> Owners { get; set; } = [];

    /// <summary>How many edges of each kind there are more, or less.</summary>
    public Dictionary<string, int> Kinds { get; } = new(StringComparer.Ordinal);

    /// <summary>How many nodes other than files' of each scheme there are more, or less.</summary>
    public Dictionary<string, int> Schemes { get; } = new(StringComparer.Ordinal);

    /// <summary>How often each thing is given now that was, or is, given otherwise than once (<see cref="ILinkKept.Given"/>): none where it is given once or not at all.</summary>
    public Dictionary<string, IReadOnlyList<int>?> Given { get; } = new(StringComparer.Ordinal);

    /// <summary>The files that hold a key no more, and those that do now (<see cref="ILinkKept.Holding"/>).</summary>
    public LinkMoved<string> Holds { get; } = new();

    /// <summary>The files that read a key no more, and those that do now (<see cref="ILinkKept.Reading"/>).</summary>
    public LinkMoved<string> Reads { get; } = new();

    /// <summary>The files whose part of the files' join reads a key no more, and those whose does now (<see cref="ILinkKept.Joining"/>).</summary>
    public LinkMoved<string> Joins { get; } = new();

    /// <summary>The parts of reads that read a key no more, and those that do now (<see cref="ILinkKept.ReadThrough"/>).</summary>
    public LinkMoved<uint> Through { get; } = new();

    /// <summary>How many references were found: each of the files whose references were, and of those only the bases of whose types were, their bases', once however many links the patch took.</summary>
    public int Resolved { get; set; }

    /// <summary>What the change cost: how many files' references were found, how many files stood with their extracts, and how many times the two links were made.</summary>
    public (int Found, int Held, int Links) Reached { get; set; }
}

/// <summary>What moved of who stands under a key: by the key, who goes and who comes.</summary>
internal sealed class LinkMoved<T>
{
    /// <summary>Who stands under each key no more.</summary>
    public Dictionary<uint, HashSet<T>> Gone { get; } = [];

    /// <summary>Who stands under each key now and did not.</summary>
    public Dictionary<uint, HashSet<T>> Come { get; } = [];

    /// <summary>Takes <paramref name="one"/> from under <paramref name="key"/>.</summary>
    public void Go(uint key, T one) => (Gone.TryGetValue(key, out var gone) ? gone : Gone[key] = []).Add(one);

    /// <summary>Puts <paramref name="one"/> under <paramref name="key"/>.</summary>
    public void Put(uint key, T one) => (Come.TryGetValue(key, out var come) ? come : Come[key] = []).Add(one);
}
