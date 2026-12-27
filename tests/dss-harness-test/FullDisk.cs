using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>A machine's files whose disk takes nothing of the records of one name while it is full (<see cref="IsFull"/>).</summary>
/// <param name="inner">The machine's.</param>
/// <param name="name">The name of the records' files.</param>
internal sealed class FullDisk(IFileSystem inner, string name) : PassThroughFileSystem(inner)
{
    /// <summary>What a write it does not take raises.</summary>
    public const string Why = "the disk is full";

    /// <summary>Whether it is full.</summary>
    public bool IsFull { get; set; }

    /// <summary>How many writes it did not take.</summary>
    public int Refused { get; private set; }

    /// <summary>The records of that name anywhere under <paramref name="directory"/>.</summary>
    public IReadOnlyList<string> Standing(string directory) => [.. Directory.EnumerateFiles(directory, name, SearchOption.AllDirectories)];

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        Take(path);
        base.WriteAtomic(path, write, cancellationToken);
    }

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        Take(path);
        base.WriteAtomicIntoExisting(path, write, cancellationToken);
    }

    private void Take(string path)
    {
        if (IsFull && Path.GetFileName(path) == name)
        {
            Refused++;
            throw new IOException(Why);
        }
    }
}
