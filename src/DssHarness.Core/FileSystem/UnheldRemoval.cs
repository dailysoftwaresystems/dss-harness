namespace DssHarness.Core.FileSystem;

/// <summary>What asking for the removal of a file no open holds came to (<see cref="IFileSystem.RemoveUnheld"/>).</summary>
/// <param name="End">What it came to.</param>
/// <param name="Why">Why nothing could tell whether an open holds it, a sentence, where nothing could; <see langword="null"/> otherwise.</param>
public sealed record UnheldRemoval(UnheldEnd End, string? Why = null);

/// <summary>The ends of <see cref="IFileSystem.RemoveUnheld"/>.</summary>
public enum UnheldEnd
{
    /// <summary>The very file that was read and asked of is gone from its place.</summary>
    Removed,

    /// <summary>Another open holds the file: its maker's, or one asking what this asks. Left as it stands.</summary>
    Held,

    /// <summary>Nothing stands there, or a file that is not the one asked for, left as it stands.</summary>
    NotIt,

    /// <summary>Whether an open holds the file cannot be told, or its place cannot be told to hold it still. Left as it stands.</summary>
    Untold,
}
