using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, save that a look at which names it takes for one
/// (<see cref="DssHarness.Core.Sync.ISyncTransport.TakenForOneAsync"/>) finds the two Unicode forms of an <c>é</c> as one only
/// where <paramref name="takes"/> says so: one that takes them for one, as macOS' does, or one that keeps them apart, whatever
/// this machine's does.
/// </summary>
/// <param name="inner">The file system every other member passes through to.</param>
/// <param name="takes">Whether the two forms are one name there.</param>
internal class FormsOf(IFileSystem inner, bool takes) : PassThroughFileSystem(inner)
{
    /// <summary>A file's name with its accent in one character.</summary>
    public const string Composed = "caf\u00e9.txt";

    /// <summary>The same name with its accent a character of its own.</summary>
    public const string Decomposed = "cafe\u0301.txt";

    public override PathKind KindOf(string path) => base.KindOf(Looked(path));

    public override void CreateDirectory(string path) => base.CreateDirectory(Looked(path));

    public override IEnumerable<string> EnumerateDirectories(string path) => base.EnumerateDirectories(Looked(path));

    /// <summary><paramref name="path"/>, where it is of a look's own directory, by the name this file system would find there.</summary>
    private string Looked(string path)
        => path.Contains(ScratchDirectory.Prefix + "names-", StringComparison.Ordinal)
            ? path.Replace("e\u0301", takes ? "\u00e9" : "e-apart", StringComparison.Ordinal)
            : path;
}
