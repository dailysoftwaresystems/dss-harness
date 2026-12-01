using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The bytes of every file an agent shares with the main tree, kept beside its seed as plain files (<see cref="KeptContents"/>),
/// each named by the SHA-256 the seed already records for it: what both trees held at a shared path, which is what a
/// three-way merge of that path starts from. The seed is not changed by them - it names digests, and a digest names a file
/// here - so a seed written before any copy was kept reads as it always did, and has none.
/// </summary>
/// <remarks>
/// The copies are pruned to what the seed names each time the seed is written, and removed when their agent is deleted. One
/// that cannot be kept, pruned or removed never fails the command that met it: the path is recorded all the same, and why
/// is said.
/// </remarks>
/// <param name="fileSystem">Reads and writes the copies.</param>
/// <param name="permissions">Writes each copy as a file that is not run.</param>
/// <param name="layout">The agent's orchestrator, which spells where they are kept.</param>
/// <param name="agent">The agent's name.</param>
internal sealed class SharedCopies(IFileSystem fileSystem, IFilePermissions permissions, OrchestratorLayout layout, string agent)
{
    private readonly KeptContents _kept = new(fileSystem, permissions, digest => layout.SharedFile(agent, digest));

    /// <summary>The directory the copies are kept in.</summary>
    public string Directory { get; } = layout.SharedDirectory(agent);

    /// <summary>
    /// Keeps the bytes of the file at <paramref name="holding"/> under <paramref name="digest"/>, where no copy kept under
    /// it holds them already (<see cref="KeptContents.KeepAsync(string, string?, string, CancellationToken)"/>): a file of
    /// any size, since a merge of any size starts from them.
    /// </summary>
    /// <param name="digest">The SHA-256 the seed records, which <paramref name="holding"/> must hold.</param>
    /// <param name="root">The root of the tree whose copy <paramref name="holding"/> is, read with no link on the way; null for a version the main tree's history held.</param>
    /// <param name="holding">A file that holds those bytes: one of the two trees' copies, or a version the main tree's history held.</param>
    /// <param name="cancellationToken">Stops it before the copy is put in place.</param>
    /// <returns>Why they could not be kept; null where they were, or are already.</returns>
    public Task<string?> KeepAsync(string digest, string? root, string holding, CancellationToken cancellationToken)
        => _kept.KeepAsync(digest, root, holding, cancellationToken);

    /// <summary>The copy kept under <paramref name="digest"/>, read again and hashed, or null where none was kept (<see cref="KeptContents.FindAsync"/>).</summary>
    /// <param name="digest">A SHA-256 the seed records.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">Whether one is kept, or what it holds, could not be read.</exception>
    public Task<KeptContent?> FindAsync(string digest, CancellationToken cancellationToken) => _kept.FindAsync(digest, cancellationToken);

    /// <summary>
    /// Removes every kept file <paramref name="seed"/> names no digest for: a copy of bytes no path shares any more, and
    /// what a copy that stopped part way left. Asked once the seed is written, so a copy is never gone that the seed on
    /// disk still names.
    /// </summary>
    /// <param name="seed">The seed as it was just written.</param>
    /// <returns>What could not be removed, each with why; the next write of the seed prunes it.</returns>
    public IReadOnlyList<string> Prune(SeedRecord seed)
    {
        ArgumentNullException.ThrowIfNull(seed);

        var left = new List<(string File, string Why)>();

        try
        {
            if (!fileSystem.DirectoryExists(Directory))
            {
                return [];
            }

            var named = seed.Paths.Values.ToHashSet(StringComparer.Ordinal);

            foreach (var file in fileSystem.EnumerateFiles(Directory, recursive: false).Where(file => !named.Contains(Path.GetFileName(file))).Order(StringComparer.Ordinal).ToList())
            {
                try
                {
                    fileSystem.DeleteFile(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    left.Add((file, ex.Message.TrimEnd('.')));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [$"the copies kept in '{Directory}' could not be pruned to what the seed names: {ex.Message.TrimEnd('.')}; the next write of the seed prunes them"];
        }

        // One line however many: a directory nothing can be removed from would otherwise say so for every file in it.
        return ReportText.FailedInOneLine(
            [.. left.Select(copy => (Path.GetFileName(copy.File), copy.Why))],
            "kept copy",
            (name, why) => $"a kept copy the seed no longer names, '{Path.Combine(Directory, name)}', could not be removed: {why}; the next write of the seed removes it",
            (counted, names, why) => $"{counted} the seed no longer names, in '{Directory}', could not be removed - {names}: {why}; the next write of the seed removes them");
    }

    /// <summary>Removes every copy, with their directory: what deleting the agent does, once its record says it is deleted.</summary>
    /// <returns>Why they could not be removed, or null.</returns>
    public string? Remove()
    {
        try
        {
            fileSystem.DeleteDirectory(Directory);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"the bytes of the files it shared are still kept in '{Directory}', which could not be removed: {ex.Message.TrimEnd('.')}; "
                + "deleting its orchestrator removes them with its directory";
        }
    }
}
