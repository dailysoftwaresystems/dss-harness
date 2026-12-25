namespace DssHarness.Core.FileSystem;

/// <summary>
/// A directory, or a file, was to be made or written at or beneath a place held made once (<see cref="IFileSystem.MadeOnce"/>)
/// and the place no longer stands: nothing was made, and the place stays removed - what was to be written there is not
/// kept. Raised for whatever failure a write met once the place is gone, wherever in the write it was met - a directory's
/// make, a whole write's temporary or its put in place, a file opened to append or to write, a copy, a directory moved or a
/// file renamed there - so the removal is one
/// thing to every reader (<see cref="Results.KnownCauses.Meaning"/>: refused, in its own words), never a file failure of
/// one write's step.
/// </summary>
/// <param name="place">The place held made once.</param>
/// <param name="path">The directory or file that was to be made or written.</param>
/// <param name="met">The failure the write met once the place was gone; null where nothing was tried.</param>
public sealed class PlaceRemovedException(string place, string path, Exception? met = null)
    : DirectoryNotFoundException($"'{place}' was removed, and is not made again, so '{path}' at or beneath it was not made", met)
{
    /// <summary>The place held made once.</summary>
    public string Place { get; } = place;
}
