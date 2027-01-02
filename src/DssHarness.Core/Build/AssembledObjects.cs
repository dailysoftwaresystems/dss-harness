using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>An object made of an assembler's source, by what its assembler took in as it was made.</summary>
/// <param name="Source">The source, whole.</param>
/// <param name="LastWriteTimeUtc">When the object was written.</param>
/// <param name="Length">How many bytes it holds.</param>
/// <param name="TakenIn">Each file its assembler took in that its build tool is not told of, whole, with what it held, by its hash (<see cref="BuildRecord.HeldAsync"/>).</param>
internal sealed record AssembledObject(string Source, DateTime LastWriteTimeUtc, long Length, IReadOnlyDictionary<string, string> TakenIn);

/// <summary>
/// The objects of assembler's sources in a build directory of ninja's, by what each was made of that ninja is not told of, kept there from build to build: what the harness has one made again by (<see cref="BuildService"/>), and what says which files each
/// read to whatever asks what the build compiled (<see cref="NinjaRebuildGraph.ReadRecordsAsync"/>).
/// </summary>
/// <param name="Objects">Each, by its object, whole.</param>
internal sealed record AssembledObjects(IReadOnlyDictionary<string, AssembledObject> Objects)
{
    /// <summary>Where they are kept, beside what a build found.</summary>
    private static readonly string Name = Path.Combine(BuildProof.DirectoryName, "assembled");

    /// <summary>None: what stands is then not known to be of what is there.</summary>
    private static AssembledObjects None { get; } = new(new Dictionary<string, AssembledObject>());

    /// <summary>What is kept in <paramref name="buildDirectory"/>; none where nothing is, or it cannot be read, by which each object that is there is of nothing that is known, and is made again.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="buildDirectory">The build directory.</param>
    public static AssembledObjects In(IFileSystem fileSystem, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        try
        {
            var file = Path.Combine(buildDirectory, Name);

            if (!fileSystem.IsFileOrUnlooked(file))
            {
                return None;
            }

            using var stream = fileSystem.OpenRead(file);
            return JsonSerializer.Deserialize<AssembledObjects>(stream, JsonStateFile.LineOptions) is { Objects: not null } kept ? kept : None;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            return None;
        }
    }

    /// <summary>What <paramref name="output"/> was made of, where it stands as it stood when that was kept; null where nothing says.</summary>
    /// <param name="fileSystem">Looks at it.</param>
    /// <param name="output">The object, whole.</param>
    public AssembledObject? Of(IFileSystem fileSystem, string output)
        => Objects.TryGetValue(output, out var kept) && Standing(fileSystem, output) == (kept.LastWriteTimeUtc, kept.Length) ? kept : null;

    /// <summary>When <paramref name="output"/> was written and how long it is; null where it is not there.</summary>
    /// <param name="fileSystem">Looks at it.</param>
    /// <param name="output">The object, whole.</param>
    public static (DateTime Written, long Length)? Standing(IFileSystem fileSystem, string output)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return fileSystem.StandingOf(output) is { } standing ? (fileSystem.WrittenAtName(output), standing.Length) : null;
    }

    /// <summary>Keeps them in <paramref name="buildDirectory"/>, through no link; nothing is written where there are none and none were kept.</summary>
    /// <param name="fileSystem">Writes them.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">They could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write them.</exception>
    public void Keep(IFileSystem fileSystem, string treeRoot, string buildDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Path.Combine(buildDirectory, Name);

        if (Objects.Count > 0 || fileSystem.IsFileOrUnlooked(file))
        {
            UnfollowedFiles.Write(fileSystem, treeRoot, file, stream => JsonSerializer.Serialize(stream, this, JsonStateFile.LineOptions));
        }
    }
}
