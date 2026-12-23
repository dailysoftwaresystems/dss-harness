using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Build;

/// <summary>
/// What a build directory of CMake's holds. Taken as a build begins, it says what that build found: what is there beside
/// it later is new, and what is as it was then was made before. Kept in the directory until a build that has run all its
/// phases has recorded what it came to: one that fails, or is stopped, leaves what it made to the next one to judge by.
/// </summary>
/// <param name="Files">
/// When each file there was last written, whole, and each source that is generated elsewhere. A date says by being the
/// same that a file can be the one it was, and nothing by being earlier or later: a clock can be set between two.
/// </param>
/// <param name="Links">Where each link to a directory there leads, whole: nothing below one is listed.</param>
/// <param name="Made">
/// Each file that the rules of the CMake builds there make, there or not, whole; and, of what a build found, those of the
/// builds before it that had not run all their phases: what none makes any more is there still.
/// </param>
/// <param name="Lengths">How many bytes each of <paramref name="Files"/> held.</param>
/// <param name="Held">
/// What each of them that a step of a build there reads held, by its hash, where it could be read: one written again
/// with the date and the length it had, as an archive whose entries keep theirs unpacks it, is told apart by that alone.
/// </param>
/// <remarks>
/// What was kept by a build that did not say how long each was, or what it held, is no longer read: the next build starts
/// from clean for it, as it cannot tell what was written again with its date.
/// </remarks>
internal sealed record FilesFound(
    IReadOnlyDictionary<string, DateTime> Files,
    IReadOnlyDictionary<string, string> Links,
    IReadOnlyList<string> Made,
    IReadOnlyDictionary<string, long> Lengths,
    IReadOnlyDictionary<string, string> Held)
{
    /// <summary>Where it is kept, beside what says what each project's build came to.</summary>
    private static readonly string Name = Path.Combine(BuildProof.DirectoryName, "found");

    /// <summary>What a build from clean finds, of its directory.</summary>
    public static FilesFound Nothing { get; } = new(
        new Dictionary<string, DateTime>(),
        new Dictionary<string, string>(),
        [],
        new Dictionary<string, long>(),
        new Dictionary<string, string>());

    /// <summary>
    /// Whether <paramref name="file"/>, as both list it, is what it was in <paramref name="then"/>: there in both, with the
    /// same date and the same length, and with the same hash where both hold one (<see cref="Held"/>).
    /// </summary>
    /// <param name="then">What was there before.</param>
    /// <param name="file">The file, whole, as it is listed.</param>
    public bool IsAsIn(FilesFound then, string file)
    {
        ArgumentNullException.ThrowIfNull(then);

        return then.Files.TryGetValue(file, out var was) && Files.TryGetValue(file, out var written) && was == written
            && (!then.Lengths.TryGetValue(file, out var length) || !Lengths.TryGetValue(file, out var holds) || length == holds)
            && (!then.Held.TryGetValue(file, out var hash) || !Held.TryGetValue(file, out var now) || hash == now);
    }

    /// <summary>What the last build in <paramref name="buildDirectory"/> found, where it is still kept; <see langword="null"/> where it is not.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">It could not be read, or it says less than it is to, as what an earlier build kept does.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static FilesFound? In(IFileSystem fileSystem, string treeRoot, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Path.Combine(buildDirectory, Name);

        if (!fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        using var stream = UnfollowedFiles.OpenRead(fileSystem, treeRoot, file);

        try
        {
            return JsonSerializer.Deserialize<FilesFound>(stream, JsonStateFile.LineOptions)
                ?? throw new IOException("what the last build there found says nothing");
        }
        catch (JsonException ex)
        {
            throw new IOException($"what the last build there found cannot be read: {ReportText.Sentence(JsonStateFile.Placed(ex) ?? ex.Message)}", ex);
        }
    }

    /// <summary>Keeps it in <paramref name="buildDirectory"/>, through no link, as what a build that begins now found.</summary>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">It could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    public void Keep(IFileSystem fileSystem, string treeRoot, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        UnfollowedFiles.Write(
            fileSystem,
            treeRoot,
            Path.Combine(buildDirectory, Name),
            stream => JsonSerializer.Serialize(stream, this, JsonStateFile.LineOptions));
    }

    /// <summary>Forgets what is kept in <paramref name="buildDirectory"/>, as a build has run all its phases and recorded what it came to.</summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">It could not be removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove it.</exception>
    public static void Forget(IFileSystem fileSystem, string treeRoot, string buildDirectory)
        => UnfollowedFiles.Delete(fileSystem, treeRoot, Path.Combine(buildDirectory, Name));
}
