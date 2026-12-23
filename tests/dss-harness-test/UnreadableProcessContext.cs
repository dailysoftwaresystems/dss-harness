using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// The current directory of a process standing in a directory since removed, as Linux and macOS answer it: it cannot be
/// read at all.
/// </summary>
public sealed class UnreadableProcessContext : IProcessContext
{
    /// <summary>Why it cannot be read.</summary>
    public const string Why = "the directory this process stands in was removed";

    /// <inheritdoc/>
    public string CurrentDirectory => throw new FileNotFoundException(Why);
}
