using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What tells one state of a file a C# build reads outside the tree from another - the one rule what C#'s resolver keeps of
/// a project (<see cref="CSharpResolver"/>), what its compilations read (<see cref="CSharpCompilations"/>) and the generators
/// each analyzer is read to declare (<see cref="CSharpGenerators"/>) go by, so no file of theirs is told by its size and write
/// time. An assembly - one a build is given, an analyzer it runs, the build's own compiler - is told by its module version
/// id (MVID), read from its metadata through System.Reflection.Metadata. It is the id the
/// .NET SDK's own <c>CopyRefAssembly</c> task decides by whether an assembly changed (dotnet/roslyn,
/// <c>src/Compilers/Core/MSBuildTask/CopyRefAssembly.cs</c>: the copy is skipped only where the source's MVID is not empty
/// and equals the destination's; a source whose MVID cannot be read, or reads empty, is copied) - which that task reads from
/// the copy of it a reference assembly keeps in its <c>.mvid</c> section (<c>MvidReader.cs</c> beside it), and which every
/// .NET assembly's metadata names, a reference assembly's or not. A compile gives an assembly a new MVID each time - a
/// deterministic one derives it from what it emits - so an assembly rewritten in place moves its id whatever its size and
/// write time. A file whose MVID cannot be told - one of no .NET metadata (a native image, bytes of no image) or of an empty
/// MVID, which that task copies - is told by its content's digest (<see cref="FileContentHash"/>), and so is a file of the
/// build's that is no assembly, its restore's assets (<see cref="ContentOf"/>): exact, and linear in its bytes.
/// </summary>
public static class CSharpAssemblyIds
{
    /// <summary>The id of the assembly at <paramref name="path"/> as it stands (<see cref="Of(Stream)"/>); null where it is not there.</summary>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file's full path.</param>
    /// <exception cref="IOException">The file is there and cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is there and may not be read.</exception>
    public static string? Of(IFileSystem fileSystem, string path) => Read(fileSystem, path, assembly: true);

    /// <summary>
    /// The id of the file at <paramref name="path"/>, one that is no assembly, as it stands: <c>content:</c> and its content's
    /// digest (<see cref="FileContentHash.OfStream"/>); null where it is not there.
    /// </summary>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file's full path.</param>
    /// <exception cref="IOException">The file is there and cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is there and may not be read.</exception>
    public static string? ContentOf(IFileSystem fileSystem, string path) => Read(fileSystem, path, assembly: false);

    /// <summary>
    /// The id of the image <paramref name="image"/> holds from where it stands: <c>mvid:</c> and its MVID where its metadata
    /// names one that is not empty - its headers and metadata alone read - else <c>content:</c> and its content's digest.
    /// </summary>
    /// <param name="image">A readable stream that seeks, left open.</param>
    /// <exception cref="IOException">The stream cannot be read.</exception>
    public static string Of(Stream image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var start = image.Position;

        try
        {
            if (MetadataOf(image) is { } held)
            {
                using var provider = held;
                var metadata = provider.GetMetadataReader();
                var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);

                if (mvid != Guid.Empty)
                {
                    return "mvid:" + mvid.ToString("D", CultureInfo.InvariantCulture);
                }
            }
        }
        catch (BadImageFormatException)
        {
            // No image a metadata reader reads: told by its content, below.
        }

        image.Position = start;
        return Content(image);
    }

    /// <summary>
    /// The metadata of the image <paramref name="image"/> holds from where it stands, read as bytes; null of one that has none. Never by a reader of the image, which maps a large file: Linux and macOS end a process that reads a map of a file cut short
    /// meanwhile, as a build that writes the assembly again leaves it.
    /// </summary>
    /// <param name="image">A readable stream that seeks, left open.</param>
    /// <exception cref="BadImageFormatException">It is no image, or ends before its metadata does.</exception>
    /// <exception cref="IOException">The stream cannot be read.</exception>
    internal static MetadataReaderProvider? MetadataOf(Stream image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var start = image.Position;
        var headers = new PEHeaders(image, 0, isLoadedImage: false);

        if (headers.MetadataSize <= 0)
        {
            return null;
        }

        if (image.Length - start - headers.MetadataStartOffset < headers.MetadataSize)
        {
            throw new BadImageFormatException("the image ends before its metadata does");
        }

        var held = new byte[headers.MetadataSize];
        image.Position = start + headers.MetadataStartOffset;
        image.ReadExactly(held);
        return MetadataReaderProvider.FromMetadataImage(System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(held));
    }

    /// <summary>
    /// The id of the file at <paramref name="path"/> as it stands, read now - by <see cref="Of(IFileSystem, string)"/> where it
    /// is an <paramref name="assembly"/>, else by <see cref="ContentOf"/> -, or why it cannot be read: the one reading of a
    /// file a key watches, which a project's key and a run's load of an SDK's compiler both tell its state by, so the two never
    /// see it otherwise.
    /// </summary>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="path">The file's full path.</param>
    /// <param name="assembly">Whether it is an assembly.</param>
    internal static (string? Id, string? Unread) Told(IFileSystem fileSystem, string path, bool assembly)
    {
        try
        {
            return (Read(fileSystem, path, assembly), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>The id of the file at <paramref name="path"/> - by <see cref="Of(Stream)"/> where it is an <paramref name="assembly"/>, else by its content - or null where it is not there.</summary>
    private static string? Read(IFileSystem fileSystem, string path, bool assembly)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!fileSystem.IsFileOrUnlooked(path))
        {
            return null;
        }

        using var stream = fileSystem.OpenRead(path);

        if (!assembly)
        {
            return Content(stream);
        }

        if (stream.CanSeek)
        {
            return Of(stream);
        }

        // A file system may give a stream that does not seek: its bytes are read whole, which a reader of an image needs.
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        return Of(copy);
    }

    /// <summary>What <paramref name="stream"/> holds from where it stands, told by its content: <c>content:</c> and its digest.</summary>
    private static string Content(Stream stream) => "content:" + FileContentHash.OfStream(stream);
}
