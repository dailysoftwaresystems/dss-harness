using DssHarness.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// This system's way of acting on held directories, where <paramref name="gone"/> - a directory a walk comes back to - is
/// removed by <paramref name="then"/> just before it is held again, <paramref name="times"/> times, and is then answered as
/// macOS answers it: no such directory, whatever this system would climb to from a directory removed. Each directory listed
/// is kept, in order.
/// </summary>
/// <param name="gone">The directory, as the walk names it.</param>
/// <param name="then">What another process does to the tree at that moment.</param>
/// <param name="times">How many times it does it.</param>
internal sealed class GoneWhileBelowNative(string gone, Action then, int times = 1) : PassThroughNative
{
    private int _left = times;

    /// <summary>How many times it was done.</summary>
    public int Done { get; private set; }

    /// <summary>The directories listed, in order.</summary>
    public List<string> Listed { get; } = [];

    /// <inheritdoc/>
    public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
    {
        if (_left == 0 || !string.Equals(path, gone, StringComparison.Ordinal))
        {
            return base.OpenAbove(child, identity, path);
        }

        _left--;
        Done++;
        then();

        throw new DirectoryNotFoundException($"Could not find a part of the path '{path}'.");
    }

    /// <inheritdoc/>
    public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
    {
        Listed.Add(path);
        return base.Entries(directory, path);
    }
}
