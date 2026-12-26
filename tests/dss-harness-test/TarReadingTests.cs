using System.Formats.Tar;
using System.Text;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The reader of tars: what it reads held to .NET's own, over archives others made, and how little of a header it holds.</summary>
public sealed class TarReadingTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    /// <summary>Each form .NET writes is read as .NET reads it: names of every length a form holds, links, devices, files of every fit in their blocks.</summary>
    [Theory]
    [InlineData(TarEntryFormat.V7)]
    [InlineData(TarEntryFormat.Ustar)]
    [InlineData(TarEntryFormat.Pax)]
    [InlineData(TarEntryFormat.Gnu)]
    public async Task ATarOfDotNets_IsReadAsDotNetReadsIt(TarEntryFormat format)
    {
        using var made = new MemoryStream();

        using (var tar = new TarWriter(made, format, leaveOpen: true))
        {
            if (format == TarEntryFormat.Pax)
            {
                tar.WriteEntry(new PaxGlobalExtendedAttributesTarEntry(new Dictionary<string, string> { ["comment"] = "of all" }));
            }

            var names = new List<string> { "a", "b/", "b/empty", "b/one", "b/block", "b/past", new string('n', 99), $"{new string('d', 60)}/{new string('n', 60)}", "b/\u00e9\u4e2d.txt", new string('l', 200) + "/" + new string('m', 200) };
            var sizes = new[] { 5, 0, 0, 1, 512, 513, 3, 1024, 7, 100_000 };

            // The first form holds no name past a hundred letters, ustar's none past a prefix and a hundred, and neither one that is no ASCII.
            var held = format switch { TarEntryFormat.V7 => 7, TarEntryFormat.Ustar => 8, _ => names.Count };

            for (var index = 0; index < held; index++)
            {
                var type = names[index][^1] == '/' ? TarEntryType.Directory : format == TarEntryFormat.V7 ? TarEntryType.V7RegularFile : TarEntryType.RegularFile;
                TarEntry entry = format switch
                {
                    TarEntryFormat.V7 => new V7TarEntry(type, names[index]),
                    TarEntryFormat.Ustar => new UstarTarEntry(type, names[index]),
                    TarEntryFormat.Pax => new PaxTarEntry(type, names[index]),
                    _ => new GnuTarEntry(type, names[index]),
                };

                if (type != TarEntryType.Directory)
                {
                    entry.DataStream = new MemoryStream([.. Enumerable.Range(0, sizes[index]).Select(static at => (byte)(at % 251))]);
                }

                tar.WriteEntry(entry);
            }

            if (format != TarEntryFormat.V7)
            {
                tar.WriteEntry(format == TarEntryFormat.Gnu
                    ? new GnuTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = new string('t', 300) }
                    : format == TarEntryFormat.Pax ? new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = new string('t', 300) }
                    : new UstarTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "a" });
                tar.WriteEntry(format switch
                {
                    TarEntryFormat.Gnu => new GnuTarEntry(TarEntryType.Fifo, "pipe"),
                    TarEntryFormat.Pax => new PaxTarEntry(TarEntryType.Fifo, "pipe"),
                    _ => new UstarTarEntry(TarEntryType.Fifo, "pipe"),
                });
            }
        }

        var read = await SameAsync(made.ToArray());

        Assert.Equal(format switch { TarEntryFormat.V7 => 7, TarEntryFormat.Ustar => 10, _ => 12 }, read);
    }

    /// <summary>Each form the tar of this system writes - GNU's on Linux, bsdtar on macOS and Windows - and git's own is read as .NET reads it.</summary>
    [Fact]
    public async Task ATarOfThisSystemsOwn_AndOfGits_IsReadAsDotNetReadsIt()
    {
        var tree = Path.Combine(_temp.Path, "tree");
        var deep = Path.Combine(tree, new string('d', 80), new string('e', 80));
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(tree, "a.txt"), "alpha");
        File.WriteAllText(Path.Combine(tree, "empty"), string.Empty);
        File.WriteAllBytes(Path.Combine(tree, "block"), new byte[512]);
        File.WriteAllBytes(Path.Combine(deep, new string('f', 120)), new byte[70_000]);

        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(tree, "link"), "a.txt");
            Assert.True((await RunAsync("ln", "a.txt", "hard")).Succeeded);
        }

        var read = new List<string>();

        foreach (var format in new[] { "v7", "ustar", "pax", "gnu", "gnutar", "oldgnu" })
        {
            // A form this tar does not write, or one that holds no name so long, is no form to read here.
            if (await RunAsync("tar", $"--format={format}", "-cf", "../made.tar", ".") is { Succeeded: true })
            {
                await SameAsync(File.ReadAllBytes(Path.Combine(_temp.Path, "made.tar")));
                read.Add(format);
            }
        }

        Assert.Contains("pax", read);
        Assert.Contains(read, static format => format.StartsWith("gnu", StringComparison.Ordinal));

        await _harness.RunGitAsync(tree, ["init", "-q"], Token);
        await _harness.RunGitAsync(tree, ["add", "-A"], Token);
        await _harness.RunGitAsync(tree, ["-c", "user.name=t", "-c", "user.email=t@example.test", "commit", "-q", "-m", "all"], Token);
        await _harness.RunGitAsync(tree, ["archive", "--format=tar", "-o", "../git.tar", "HEAD"], Token);
        await SameAsync(File.ReadAllBytes(Path.Combine(_temp.Path, "git.tar")));

        Task<ProcessResult> RunAsync(string program, params string[] arguments)
            => _harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = tree }, Token);
    }

    /// <summary>What an extended header says beside a name and a size is passed over and not held, however long; a name past a path's length is refused as its length says it, none of it read.</summary>
    [Fact]
    public async Task AnExtendedHeader_IsHeldByItsNameAndSizeAlone()
    {
        const int Long = 64 << 20;
        var value = $"{Long + 20} comment=";
        var words = Encoding.ASCII.GetBytes(value + new string('c', Long + 20 - value.Length - 1) + "\n17 path=here.txt\n10 size=5\n");
        var name = $"{Long + 20} path=";
        var longName = Encoding.ASCII.GetBytes(name + new string('n', Long + 20 - name.Length - 1) + "\n");
        using var passed = new MemoryStream([.. Entry('x', words), .. Entry('0', "alpha"u8), .. new byte[1024]]);
        using var refused = new MemoryStream([.. Entry('x', longName), .. Entry('0', "alpha"u8), .. new byte[1024]]);
        using var refusedOfGnu = new MemoryStream([.. Entry('L', new string('n', Long).Select(static letter => (byte)letter).ToArray()), .. Entry('0', "alpha"u8), .. new byte[1024]]);

        // Every read of it ends as it is asked, so all of it is this thread's.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var head = await new TarReading(passed).NextAsync(Token);
        var held = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(new TarEntryHead("here.txt", '0', 5, InPieces: false), head);
        Assert.InRange(held, 0, Long / 4);

        foreach (var tar in new[] { refused, refusedOfGnu })
        {
            var why = await Assert.ThrowsAsync<ArchiveRefusedException>(() => new TarReading(tar).NextAsync(Token));
            Assert.Equal("its entry 1 has a name this system holds no entry by", why.Message);
            Assert.InRange(tar.Position, 0, 110_000);
        }
    }

    /// <summary>GNU's old file with holes keeps more of its map in blocks before its bytes: told as in pieces, and the entry after it is read where it stands.</summary>
    [Fact]
    public async Task AFileWithHoles_IsToldAsInPieces_AndTheNextEntryIsRead()
    {
        var holes = Entry('S', "pieces"u8, header => header[482] = 1);
        using var tar = new MemoryStream([.. holes[..512], .. new byte[504], 1, .. new byte[7], .. new byte[512], .. holes[512..], .. Entry('0', "alpha"u8), .. new byte[1024]]);
        var reading = new TarReading(tar);

        Assert.Equal(new TarEntryHead("name", 'S', 6, InPieces: true), await reading.NextAsync(Token));
        Assert.Equal(new TarEntryHead("name", '0', 5, InPieces: false), await reading.NextAsync(Token));
        Assert.Null(await reading.NextAsync(Token));
    }

    private static async Task<int> SameAsync(byte[] tar)
    {
        var (expected, actual) = (new List<(string, char, string)>(), new List<(string, char, string)>());

        await using (var reader = new TarReader(new MemoryStream(tar)))
        {
            while (await reader.GetNextEntryAsync(cancellationToken: Token) is { } entry)
            {
                if (entry.EntryType == TarEntryType.GlobalExtendedAttributes)
                {
                    continue;
                }

                using var bytes = new MemoryStream();

                if (entry.DataStream is { } data)
                {
                    await data.CopyToAsync(bytes, Token);
                }

                expected.Add((entry.Name, (char)entry.EntryType, Convert.ToHexString(bytes.ToArray())));
            }
        }

        var reading = new TarReading(new MemoryStream(tar));
        var piece = new byte[700];

        while (await reading.NextAsync(Token) is { } head)
        {
            using var bytes = new MemoryStream();

            while (await reading.ReadAsync(piece, Token) is var read and > 0)
            {
                bytes.Write(piece, 0, read);
            }

            Assert.Equal((head.Length, false), (bytes.Length, head.InPieces));
            actual.Add((head.Name, head.Type, Convert.ToHexString(bytes.ToArray())));
        }

        Assert.NotEmpty(expected);
        Assert.Equal(expected, actual);

        return actual.Count;
    }

    /// <summary>One header named "name" and its bytes, filled to whole blocks.</summary>
    private static byte[] Entry(char type, ReadOnlySpan<byte> bytes, Action<byte[]>? also = null)
    {
        var header = new byte[512];
        "name"u8.CopyTo(header);
        Encoding.ASCII.GetBytes(Convert.ToString(bytes.Length, 8).PadLeft(11, '0')).CopyTo(header, 124);
        header[156] = (byte)type;
        "ustar\0"u8.CopyTo(header.AsSpan(257));
        also?.Invoke(header);
        header.AsSpan(148, 8).Fill((byte)' ');
        Encoding.ASCII.GetBytes(Convert.ToString(header.Sum(static one => one), 8).PadLeft(6, '0') + "\0 ").CopyTo(header, 148);

        return [.. header, .. bytes, .. new byte[(512 - (bytes.Length % 512)) % 512]];
    }
}
