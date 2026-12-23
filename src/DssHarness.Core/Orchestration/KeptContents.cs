using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>The bytes kept under one digest.</summary>
/// <param name="File">Where they are kept.</param>
/// <param name="Holds">Whether the file still holds them: read again, it hashes to its name.</param>
internal sealed record KeptContent(string File, bool Holds);

/// <summary>
/// Files' bytes kept as plain files, each named by its own SHA-256, so one content is kept once whatever names it, and a
/// record that names a digest names a file: what both trees shared (<see cref="SharedCopies"/>), and each side of an
/// agent's own change (<see cref="Flow.ItemChanges"/>).
/// </summary>
/// <remarks>
/// One is written from bytes required to hash to the digest it is named by, and proved (<see cref="VerifiedFileCopy"/>), so
/// none is ever kept that is not the bytes named; read back, it is hashed again and used only where it still hashes to its
/// name. It is a file of its own, whatever the file it was kept from - so it is written anew and never copied, which would
/// carry the other's attributes: never read-only, and never one that can be run. A digest whose file still holds its bytes
/// is kept already, and is not written again.
/// </remarks>
/// <param name="fileSystem">Reads and writes the files.</param>
/// <param name="permissions">Writes each as a file that is not run.</param>
/// <param name="fileOf">Where the bytes of a digest are kept, as the layout spells it.</param>
internal sealed class KeptContents(IFileSystem fileSystem, IFilePermissions permissions, Func<string, string> fileOf)
{
    /// <summary>
    /// Keeps the bytes of the file at <paramref name="holding"/> under <paramref name="digest"/>, where no file kept under
    /// it holds them already: a file of any size, opened once, whose bytes as they are read are what is hashed and kept.
    /// </summary>
    /// <param name="digest">The SHA-256 to keep them under, which <paramref name="holding"/> must hold.</param>
    /// <param name="root">The root of the tree <paramref name="holding"/> is read from with no link on the way, where an agent works over it; null for a file none does.</param>
    /// <param name="holding">A file that holds those bytes.</param>
    /// <param name="cancellationToken">Stops it before the file is put in place.</param>
    /// <returns>Why they could not be kept; null where they were, or are already.</returns>
    public Task<string?> KeepAsync(string digest, string? root, string holding, CancellationToken cancellationToken)
        => KeepWrittenAsync(
            digest,
            file => VerifiedFileCopy.RewriteAsync(fileSystem, permissions, root, holding, file, digest, executable: false, cancellationToken),
            cancellationToken);

    /// <summary>Keeps <paramref name="contents"/>, bytes no file holds, under their own digest, where no file kept under it holds them already.</summary>
    /// <param name="contents">The bytes.</param>
    /// <param name="cancellationToken">Stops it before the file is put in place.</param>
    /// <returns>Their SHA-256, with why they could not be kept; null where they were, or are already.</returns>
    public async Task<(string Digest, string? Why)> KeepAsync(byte[] contents, CancellationToken cancellationToken)
    {
        var digest = FileContentHash.Of(contents);

        return (
            digest,
            await KeepWrittenAsync(
                digest,
                file => VerifiedFileCopy.WriteAsync(fileSystem, permissions, contents, file, executable: false, cancellationToken),
                cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The file kept under <paramref name="digest"/>, read again and hashed, or null where none was kept.</summary>
    /// <param name="digest">A SHA-256.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">Whether one is kept, or what it holds, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public async Task<KeptContent?> FindAsync(string digest, CancellationToken cancellationToken)
    {
        var file = fileOf(digest);

        if (fileSystem.KindOf(file) != PathKind.File)
        {
            return null;
        }

        return new KeptContent(file, (await FileContentHash.OfAsync(fileSystem, file, cancellationToken).ConfigureAwait(false)).Content == digest);
    }

    /// <summary>Keeps the bytes <paramref name="write"/> writes to the file it is given under <paramref name="digest"/>, where no file kept there holds them already.</summary>
    private async Task<string?> KeepWrittenAsync(string digest, Func<string, Task> write, CancellationToken cancellationToken)
    {
        try
        {
            if (await FindAsync(digest, cancellationToken).ConfigureAwait(false) is not { Holds: true })
            {
                await write(fileOf(digest)).ConfigureAwait(false);
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }
}
