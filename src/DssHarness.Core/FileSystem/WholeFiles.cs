using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A whole file read or written through the file system's two streams, <see cref="IFileSystem.OpenRead"/> and
/// <see cref="IFileSystem.WriteAtomic"/>: one way a file is read and one way what is made as it is written is written, so
/// a double that changes how a file reads or writes changes it for every caller, whatever form the caller takes it in.
/// Bytes already in hand are written the file system's other way, <see cref="IFileSystem.WriteAllBytesAtomicAsync"/>,
/// which a double changes apart.
/// </summary>
public static class WholeFiles
{
    /// <summary>UTF-8 without a byte order mark, as every file the harness writes is.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Reads a whole file as text: UTF-8, unless a byte order mark says otherwise.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    public static string ReadAllText(this IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var reader = new StreamReader(fileSystem.OpenRead(path), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Reads a whole file's bytes, as they are.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    public static byte[] ReadAllBytes(this IFileSystem fileSystem, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        using var stream = fileSystem.OpenRead(path);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>Reads a whole file's bytes, as they are, stopping between one block and the next when asked.</summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static async Task<byte[]> ReadAllBytesAsync(this IFileSystem fileSystem, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        // Opened as every read of a tree's file is, sharing with the tools that hold one open: a sync that hashed a file
        // through OpenRead is never refused copying it for a narrower share.
        var stream = fileSystem.OpenRead(path);

        await using (stream.ConfigureAwait(false))
        {
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            return copy.ToArray();
        }
    }

    /// <summary>
    /// Writes UTF-8 text, without a byte order mark, whole and atomically (<see cref="IFileSystem.WriteAtomic"/>), encoded a
    /// little at a time: encoding the text at once takes a buffer of the most bytes it could encode to, three times its
    /// length, which the runtime's shared pool then keeps. Its bytes are on the disk before it is in its place
    /// (<see cref="WriteOnDisk"/>): an anchor registry, a configuration, a step's ledger or handoff that a power loss left as
    /// zeros would be lost with what of it no commit holds. A text written over and over, or one of many made again where it
    /// is lost, is written by <see cref="WriteAllTextUnflushed"/>.
    /// </summary>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="contents">The text.</param>
    /// <param name="cancellationToken">The stop of the work the text is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    public static void WriteAllTextAtomic(this IFileSystem fileSystem, string path, string contents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(contents);

        fileSystem.WriteOnDisk(path, stream => Encoded(stream, contents), cancellationToken);
    }

    /// <summary>
    /// Writes UTF-8 text as <see cref="WriteAllTextAtomic"/> does, its bytes on the disk when the system puts them there: for a
    /// call's progress, written over at each step of it, and for the many texts a graph's making hands a compiler or a page of
    /// its map, each made again where it is lost.
    /// </summary>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="contents">The text.</param>
    /// <param name="cancellationToken">The stop of the work the text is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    public static void WriteAllTextUnflushed(this IFileSystem fileSystem, string path, string contents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(contents);

        fileSystem.WriteAtomic(path, stream => Encoded(stream, contents), cancellationToken);
    }

    private static void Encoded(Stream stream, string contents)
        => TemporaryBeside.Written(new StreamWriter(stream, Utf8NoBom, leaveOpen: true), writer => writer.Write(contents));

    /// <summary>
    /// Writes a file whole and atomically (<see cref="IFileSystem.WriteAtomic"/>), its bytes on the disk before it is in its
    /// place (<see cref="IFileSystem.PutOnDisk"/>): a record of what stands or what was done, which nothing makes again. A power
    /// loss leaves the one before or this one, whole, never a file of zeros where either was. It costs a flush of the disk, so
    /// what is made again where it is lost - a graph's extract, a copy of the tree's - is written without it.
    /// </summary>
    /// <param name="fileSystem">The file system it is written through.</param>
    /// <param name="path">The file.</param>
    /// <param name="write">Writes the file's bytes.</param>
    /// <param name="cancellationToken">The stop of the work the file is written for, as <see cref="IFileSystem.WriteAtomic"/> takes it.</param>
    public static void WriteOnDisk(this IFileSystem fileSystem, string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(write);

        fileSystem.WriteAtomic(
            path,
            stream =>
            {
                write(stream);
                fileSystem.PutOnDisk(stream);
            },
            cancellationToken);
    }

    /// <summary>The bytes <see cref="WriteAllTextAtomic"/> writes of <paramref name="contents"/>.</summary>
    /// <param name="contents">The text.</param>
    public static byte[] BytesOf(string contents)
    {
        ArgumentNullException.ThrowIfNull(contents);

        return Utf8NoBom.GetBytes(contents);
    }
}
