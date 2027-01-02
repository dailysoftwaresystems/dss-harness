using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using Microsoft.CodeAnalysis;

namespace DssHarness.Tests;

/// <summary>
/// What tells one state of an assembly a C# build is given from another (<see cref="CSharpAssemblyIds"/>) is the id the .NET
/// SDK's own <c>CopyRefAssembly</c> task decides by: the module version id its metadata names, which each compile gives anew
/// whatever the assembly's size, as the compiler's own reader of metadata reads it. A file of no .NET metadata - a native
/// image, bytes of no image - and an assembly whose module version id is empty, which that task copies as changed, are told
/// by their content; a file not there by nothing; and one a file system gives as a stream that does not seek, read whole.
/// An assembly whose module version id alone is new is told by it, its size kept; a file of the build's that is no
/// assembly, by its content alone.
/// </summary>
public sealed class CSharpAssemblyIdsTests
{
    private const string Source = "namespace Api { public static class Thing { public static int Make() => 1; } }\n";

    /// <summary>The module version id a row gives an assembly in place of its own (<see cref="WithModuleVersionId"/>).</summary>
    internal static readonly Guid Renewed = new("20261205-0000-4000-8000-00000000c0de");

    /// <summary>
    /// An assembly is told by the module version id its metadata names, as the compiler's own reader of metadata reads it:
    /// compiled again of the same source - of the same size - it is told apart, since each compile names a new one.
    /// </summary>
    [Fact]
    public void AnAssembly_IsToldByTheModuleVersionIdItsMetadataNames_ANewOneAtEachCompile()
    {
        var first = MsbuildDouble.Emit("Api", Source);
        var second = MsbuildDouble.Emit("Api", Source);

        Assert.Equal(first.Length, second.Length);
        Assert.NotEqual(ModuleVersionIdOf(first), ModuleVersionIdOf(second));
        Assert.Equal($"mvid:{ModuleVersionIdOf(first):D}", Id(first));
        Assert.Equal($"mvid:{ModuleVersionIdOf(second):D}", Id(second));
    }

    /// <summary>
    /// A large assembly's metadata is read from its file as bytes and no map of it is made, for a build may write the file again, and a process that reads a map of a file cut short is ended on Linux and macOS. Red where the
    /// metadata comes by no read of the file.
    /// </summary>
    [Fact]
    public void ALargeAssembly_IsReadAsBytes_AndNeverMapped()
    {
        var path = typeof(CSharpAssemblyIds).Assembly.Location;
        using var reader = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(File.ReadAllBytes(path)));
        using var counting = new CountingFile(path);

        Assert.Equal($"mvid:{ModuleVersionIdOf(File.ReadAllBytes(path)):D}", CSharpAssemblyIds.Of(counting));
        Assert.InRange(counting.Taken, reader.PEHeaders.MetadataSize, long.MaxValue);
    }

    /// <summary>A file that counts the bytes read of it: a map of it takes none by a read.</summary>
    private sealed class CountingFile(string path) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public long Taken { get; private set; }

        public override int Read(byte[] buffer, int offset, int count) => Counted(base.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Counted(base.Read(buffer));

        private int Counted(int read)
        {
            Taken += read;
            return read;
        }
    }

    /// <summary>An assembly at a path is told by its id as its file holds it; a path no file is at, by nothing.</summary>
    [Fact]
    public void AnAssemblyAtAPath_IsToldByItsId_AndAPathNoFileIsAtByNothing()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("Api.dll");
        var image = MsbuildDouble.Emit("Api", Source);
        File.WriteAllBytes(path, image);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        Assert.Equal($"mvid:{ModuleVersionIdOf(image):D}", CSharpAssemblyIds.Of(files, path));
        Assert.Null(CSharpAssemblyIds.Of(files, temp.Combine("Gone.dll")));
    }

    /// <summary>
    /// An assembly a file system gives as a stream that does not seek is told by its id all the same: its bytes are read
    /// whole, which a reader of an image needs.
    /// </summary>
    [Fact]
    public void AnAssemblyGivenAsAStreamThatDoesNotSeek_IsToldByItsId()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("Api.dll");
        var image = MsbuildDouble.Emit("Api", Source);
        File.WriteAllBytes(path, image);

        Assert.Equal($"mvid:{ModuleVersionIdOf(image):D}", CSharpAssemblyIds.Of(new Unseekable(new PhysicalFileSystem(FilePermissionsFactory.Create())), path));
    }

    /// <summary>
    /// A file of no .NET metadata - a native image, a PE file of no .NET header; bytes of no image - has no module version id
    /// to tell it by: it is told by its content, the SHA-256 of its bytes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileOfNoDotnetMetadata_IsToldByItsContent(bool native)
    {
        var image = native ? Native(1) : NoImage('a');

        if (native)
        {
            // A PE file whose headers read, and which names no .NET header: a native image.
            using var stream = new MemoryStream(image, writable: false);
            Assert.Null(new PEHeaders(stream).CorHeader);
        }

        Assert.Equal($"content:{Convert.ToHexStringLower(SHA256.HashData(image))}", Id(image));
    }

    /// <summary>
    /// An assembly whose metadata names an empty module version id - which the SDK's task cannot tell by, and copies as
    /// changed - is told by its content: two such of one size, their content apart, are told apart.
    /// </summary>
    [Fact]
    public void AnAssemblyOfAnEmptyModuleVersionId_IsToldByItsContent()
    {
        var one = OfNoModuleVersionId("One");
        var two = OfNoModuleVersionId("Two");

        Assert.Equal(Guid.Empty, ModuleVersionIdOf(one));
        Assert.Equal(Guid.Empty, ModuleVersionIdOf(two));
        Assert.Equal(one.Length, two.Length);
        Assert.Equal($"content:{Convert.ToHexStringLower(SHA256.HashData(one))}", Id(one));
        Assert.Equal($"content:{Convert.ToHexStringLower(SHA256.HashData(two))}", Id(two));
    }

    /// <summary>
    /// An assembly whose module version id alone is new - as a compile in place of it that changed nothing else leaves it,
    /// its size kept - is told by its new id, as the compiler's own reader of metadata reads it.
    /// </summary>
    [Fact]
    public void AnAssemblyWhoseModuleVersionIdAloneIsNew_IsToldByIt()
    {
        var image = MsbuildDouble.Emit("Api", Source);
        var renewed = WithModuleVersionId(image, Renewed);

        Assert.Equal(image.Length, renewed.Length);
        Assert.Equal(Renewed, ModuleVersionIdOf(renewed));
        Assert.Equal($"mvid:{Renewed:D}", Id(renewed));
    }

    /// <summary>
    /// A file of the build's that is no assembly - a restore's assets - is told by its content alone, whatever it holds, an
    /// assembly's bytes too; a path no file is at, by nothing.
    /// </summary>
    [Fact]
    public void AFileThatIsNoAssembly_IsToldByItsContentAlone_AndAPathNoFileIsAtByNothing()
    {
        using var temp = new TempDirectory();
        var restored = "{\n  \"version\": 3\n}\n";
        var assets = temp.WriteFile("project.assets.json", restored);
        var path = temp.Combine("Api.dll");
        var image = MsbuildDouble.Emit("Api", Source);
        File.WriteAllBytes(path, image);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        Assert.Equal($"content:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(restored)))}", CSharpAssemblyIds.ContentOf(files, assets));
        Assert.Equal($"content:{Convert.ToHexStringLower(SHA256.HashData(image))}", CSharpAssemblyIds.ContentOf(files, path));
        Assert.Null(CSharpAssemblyIds.ContentOf(files, temp.Combine("Gone.json")));
    }

    /// <summary>
    /// <paramref name="image"/>, an assembly's bytes, as a compile in place of it that changed nothing else leaves them: each
    /// copy of the bytes of the module version id its metadata names made those of <paramref name="id"/>, its size kept.
    /// </summary>
    internal static byte[] WithModuleVersionId(byte[] image, Guid id)
    {
        var was = ModuleVersionIdOf(image).ToByteArray();
        var now = id.ToByteArray();
        var renewed = image.ToArray();

        for (var from = 0; renewed.AsSpan(from).IndexOf(was) is var found and >= 0; from += found + was.Length)
        {
            now.CopyTo(renewed, from + found);
        }

        return renewed;
    }

    /// <summary>A native image: a PE file of x64 code and no .NET header, whose one byte of code is <paramref name="code"/> - of one size whatever the byte.</summary>
    internal static byte[] Native(byte code)
    {
        var image = new BlobBuilder();
        new NativeImage(code).Serialize(image);
        return image.ToArray();
    }

    /// <summary>Bytes of no image, a line of text ending in <paramref name="letter"/> - of one size whatever the letter.</summary>
    internal static byte[] NoImage(char letter) => Encoding.UTF8.GetBytes($"not an image {letter}\n");

    /// <summary>The id <see cref="CSharpAssemblyIds"/> tells <paramref name="image"/> by.</summary>
    private static string Id(byte[] image)
    {
        using var stream = new MemoryStream(image, writable: false);
        return CSharpAssemblyIds.Of(stream);
    }

    /// <summary>The module version id of <paramref name="image"/>, as the compiler's own reader of metadata reads it.</summary>
    private static Guid ModuleVersionIdOf(byte[] image)
    {
        using var metadata = ModuleMetadata.CreateFromImage(image);
        return metadata.GetModuleVersionId();
    }

    /// <summary>An assembly named <paramref name="name"/> of nothing but its module, whose metadata names an empty module version id.</summary>
    private static byte[] OfNoModuleVersionId(string name)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), default, default, default);
        metadata.AddAssembly(metadata.GetOrAddString(name), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);
        metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder(), deterministicIdProvider: _ => new BlobContentId(Guid.Empty, 1)).Serialize(image);
        return image.ToArray();
    }

    /// <summary>The file system, giving each file it opens to be read as a stream that does not seek.</summary>
    private sealed class Unseekable(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => new Onward(base.OpenRead(path));

        /// <summary>A stream read as the one it holds is, forward only.</summary>
        private sealed class Onward(Stream inner) : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>A native image's builder: one section of code, of the one byte it is given, and no .NET header.</summary>
    private sealed class NativeImage(byte code)
        : PEBuilder(new PEHeaderBuilder(Machine.Amd64, imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll), _ => new BlobContentId(Guid.Empty, 1))
    {
        protected override ImmutableArray<Section> CreateSections()
            => [new Section(".text", SectionCharacteristics.ContainsCode | SectionCharacteristics.MemExecute | SectionCharacteristics.MemRead)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var section = new BlobBuilder();
            section.WriteByte(code);
            return section;
        }

        protected override PEDirectoriesBuilder GetDirectories() => new();
    }
}
