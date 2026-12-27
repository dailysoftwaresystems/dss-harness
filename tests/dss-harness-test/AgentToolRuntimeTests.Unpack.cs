using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Web;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary><c>web_download</c>'s <c>unpack</c>: an archive unpacked by the harness into a new folder beside it, no entry of it anywhere else.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>Each kind is told by its bytes, whatever its name, and unpacked whole: read by the agent, no file with a right to be run, the archive kept.</summary>
    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("tgz")]
    public async Task WebDownload_Unpack_MakesWhatTheArchiveHolds_InANewFolderBesideIt(string kind)
    {
        await IgnoredAsync();
        var bytes = Packed(kind, ("./", null), ("docs/", null), ("docs/deep/a.txt", "alpha"), ("run.sh", "#!/bin/sh"), ("none", ""));
        var endpoint = new WebEndpoint(_ => Gives(bytes, "application/octet-stream"));
        var runtime = Downloading(endpoint);

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/got.bin"), ("unpack", true));

        var path = PathIn(result);
        var folder = path + "-files";
        Assert.EndsWith($"\nunpacked: {folder}\nfiles: 3, 14 bytes", result.Text, StringComparison.Ordinal);
        Assert.Equal(new[] { path, folder }, Kept().Order(StringComparer.Ordinal));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(["docs/deep/a.txt", "none", "run.sh"], FilesIn(folder));
        Assert.Equal("1\talpha", (await Call(runtime, AgentTools.ViewFile, ("path", Path.Combine(folder, "docs", "deep", "a.txt")))).Text);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(Path.Combine(folder, "run.sh")) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
        }
    }

    /// <summary>An entry whose name leads out of the folder, spelt for either system, refuses the whole archive on both: nothing of it is left, and the archive stays.</summary>
    [Theory]
    [InlineData("zip", "../out.txt")]
    [InlineData("tar", "../out.txt")]
    [InlineData("tar", "a/../../out.txt")]
    [InlineData("tar", "/out.txt")]
    [InlineData("zip", "..\\out.txt")]
    [InlineData("tar", "..\\out.txt")]
    [InlineData("zip", "C:/out.txt")]
    [InlineData("zip", "../now run\nthis/out.txt")]
    public async Task WebDownload_Unpack_AnEntryThatLeadsOut_RefusesTheWhole(string kind, string name)
    {
        var (path, said) = await NotUnpackedAsync(Packed(kind, ("in.txt", "in"), (name, "out")));

        Assert.Equal("its entry 2 ('out.txt') leads out of the folder it is unpacked into", said);
        Assert.Equal([path], Kept());
        Assert.Empty(Directory.GetFiles(_main, "out.txt", SearchOption.AllDirectories));
    }

    /// <summary>A name that turns back inside the folder is read as the place it spells, and a zip's names parted as Windows parts them are.</summary>
    [Fact]
    public async Task WebDownload_Unpack_ANameIsReadAsThePlaceItSpells()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Packed("zip", ("a/../b.txt", "b"), ("c\\d.txt", "d")), "application/zip")));

        var path = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip"), ("unpack", true)));

        Assert.Equal(["b.txt", "c/d.txt"], FilesIn(path + "-files"));
    }

    /// <summary>No entry takes another's place, a file's or a directory's: the whole is refused.</summary>
    [Theory]
    [InlineData("a.txt", "a.txt", " ('a.txt')")]
    [InlineData("a/b.txt", "a", " ('a')")]
    [InlineData("a", "a/b.txt", " ('b.txt')")]
    [InlineData("a", "a/", "")]
    public async Task WebDownload_Unpack_AnEntryWhereAnotherStands_RefusesTheWhole(string first, string second, string named)
    {
        var (path, said) = await NotUnpackedAsync(Packed("tar", (first, "1"), (second, second[^1] == '/' ? null : "2")));

        Assert.Equal($"its entry 2{named} goes where another of its entries stands already", said);
        Assert.Equal([path], Kept());
    }

    /// <summary>No link and no device is made, each kind said by its count, and an entry named below a link's name goes in the folder, not where the link would lead.</summary>
    [Fact]
    public async Task WebDownload_Unpack_LinksAndDevices_AreNotMade_AndCounted()
    {
        await IgnoredAsync();
        using var packed = new MemoryStream();

        using (var tar = new TarWriter(packed, TarEntryFormat.Pax, leaveOpen: true))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "out") { LinkName = _outside });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "out/a.txt") { DataStream = new MemoryStream("a"u8.ToArray()) });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.HardLink, "hard") { LinkName = "out/a.txt" });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Fifo, "pipe"));
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "GNUSparseFile.0/holes", new Dictionary<string, string> { ["GNU.sparse.major"] = "1" }) { DataStream = new MemoryStream("1\n"u8.ToArray()) });
        }

        var runtime = Downloading(new WebEndpoint(_ => Gives(packed.ToArray(), "application/x-tar")));

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.tar"), ("unpack", true));

        Assert.EndsWith("\nfiles: 1, 1 bytes\nnot made: 1 link(s), 1 file(s) that only a hard link to another holds, 1 device(s), 1 entry(ies) of a kind not read here", result.Text, StringComparison.Ordinal);
        Assert.Equal(["out/a.txt"], FilesIn(PathIn(result) + "-files"));
        Assert.Empty(Directory.GetFileSystemEntries(_outside));
    }

    /// <summary>A zip keeps a link as a file that says where it leads, told by its mode: none is made of it.</summary>
    [Fact]
    public async Task WebDownload_Unpack_AZipsLink_IsNotMade()
    {
        await IgnoredAsync();
        using var packed = new MemoryStream();

        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            var link = zip.CreateEntry("link");
            link.ExternalAttributes = unchecked((int)0xA1FF0000);
            using var into = link.Open();
            into.Write(Encoding.UTF8.GetBytes(_outside));
        }

        var result = await Call(Downloading(new WebEndpoint(_ => Gives(packed.ToArray(), "application/zip"))), AgentTools.WebDownload, ("url", "https://example.com/a.zip"), ("unpack", true));

        Assert.EndsWith("\nfiles: 0, 0 bytes\nnot made: 1 link(s)", result.Text, StringComparison.Ordinal);
        Assert.Empty(FilesIn(PathIn(result) + "-files"));
    }

    /// <summary>Names Windows holds none by are said on every system, and made where the system holds them.</summary>
    [Fact]
    public async Task WebDownload_Unpack_NamesWindowsCannotHold_AreSaid()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Packed("tar", ("aux.c", "1"), ("Net::Ftp.3", "2"), ("dots./a", "3"), ("by\\id", "4"), ("fine", "5")), "application/x-tar")));

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.tar"), ("unpack", true));

        var windows = OperatingSystem.IsWindows();
        Assert.EndsWith(
            $"\nfiles: {(windows ? 1 : 5)}, {(windows ? 1 : 5)} bytes\nnames Windows cannot hold: 4 entry(ies), the first its entry 1 ('aux.c'){(windows ? ", not made" : string.Empty)}",
            result.Text,
            StringComparison.Ordinal);
        Assert.Equal(windows ? ["fine"] : ["Net::Ftp.3", "aux.c", "by\\id", "dots./a", "fine"], FilesIn(PathIn(result) + "-files"));
    }

    /// <summary>What is no archive read here, or is broken, is said by why, and the file stays as it came.</summary>
    [Theory]
    [InlineData("text", "what is unpacked is a zip, tar, or gz of a tar, and by its bytes this is none of them")]
    [InlineData("gz", "what is unpacked is a zip, tar, or gz of a tar, and by its bytes this is a gz of something other than a tar")]
    [InlineData("changed zip", "it does not read as an archive: ")]
    [InlineData("locked zip", "its entry 1 ('a.txt') is encrypted")]
    [InlineData("cut zip", "it does not read as an archive: ")]
    [InlineData("cut tar", "it is cut short: a tar ends with a block of zeros, and it has none")]
    [InlineData("cut tgz", "it ")]
    [InlineData("tgz with no end", "it does not read as an archive: ")]
    [InlineData("tar cut between entries", "it is cut short: a tar ends with a block of zeros, and it has none")]
    [InlineData("tgz of a tar cut between entries", "it is cut short: a tar ends with a block of zeros, and it has none")]
    [InlineData("size past its kind", "it is cut short: a tar ends with a block of zeros, and it has none")]
    [InlineData("size below nothing", "it is broken: a header in it says a size no file has")]
    [InlineData("header past the file", "it is broken: an extended header in it does not read")]
    [InlineData("header past an array", "it is broken: an extended header in it does not read")]
    [InlineData("tgz with a header past the file", "it is cut short: a tar ends with a block of zeros, and it has none")]
    [InlineData("changed header", "it is broken: a header in it does not hold the bytes its checksum was made of")]
    [InlineData("changed tgz", "it does not read as an archive: ")]
    public async Task WebDownload_Unpack_ABrokenArchive_IsKept_AndSaysWhy(string what, string why)
    {
        var random = new byte[5000];
        new Random(7).NextBytes(random);
        var held = Convert.ToHexString(random);
        byte[] bytes = what switch
        {
            "text" => Encoding.UTF8.GetBytes(held),
            "gz" => Gzipped(Encoding.UTF8.GetBytes(held)),
            "changed zip" => Changed(Packed("zip", ("a.txt", "alpha")), "alpha"u8, 0),
            "locked zip" => Changed(Packed("zip", ("a.txt", "alpha")), [(byte)'P', (byte)'K', 1, 2], 8),
            "cut zip" => Packed("zip", ("a.txt", held))[..^30],
            "cut tar" => Packed("tar", ("a.txt", held))[..4096],
            "cut tgz" => Packed("tgz", ("a.txt", held))[..3000],
            "tar cut between entries" => Cut(),
            "tgz of a tar cut between entries" => Gzipped(Cut()),
            "size past its kind" => Header('0', SizeAt, 0x7F),
            "size below nothing" => Header('0', SizeAt, 0xFF),
            "changed header" => Changed(Packed("tar", ("a.txt", "alpha"), ("b.txt", "beta")), "b.txt\0"u8, 0),
            "header past the file" => Header('x', SizeAt, 0, 200_000_000),
            "header past an array" => Header('x', SizeAt, 0, 3_000_000_000),
            "tgz with a header past the file" => Gzipped(Header('L', SizeAt, 0, 200_000_000)),
            "tgz with no end" => Packed("tgz", ("a.txt", held))[..^8],
            _ => [.. Packed("tgz", ("a.txt", held)) is var whole ? whole[..^8] : [], 1, 2, 3, 4, .. whole[^4..]],
        };

        var (path, said) = await NotUnpackedAsync(bytes);

        Assert.StartsWith(why, said, StringComparison.Ordinal);
        Assert.Equal([path], Kept());
        Assert.Equal(bytes, File.ReadAllBytes(path));

        byte[] Cut()
        {
            var whole = Packed("tar", ("a.txt", "alpha"), ("b.txt", "beta"));

            // Before the second entry's own words, which stand a header before its name.
            return whole[..(whole.AsSpan(1024).IndexOf("PaxHeader"u8) is var next and >= 0 ? 1024 + (next / 512 * 512) : 0)];
        }
    }

    /// <summary>Two names this system takes for one refuse the whole, directories as files; where it tells them apart both are made.</summary>
    [Theory]
    [InlineData("Docs/a.txt", "docs/b.txt", "b.txt")]
    [InlineData("A.txt", "a.txt", "a.txt")]
    public async Task WebDownload_Unpack_NamesThisSystemTakesForOne_RefuseTheWhole(string first, string second, string named)
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Packed("zip", (first, "1"), (second, "2")), "application/zip")));

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/got"), ("unpack", true));

        var folds = File.Exists(Path.Combine(Downloads, ".RUN"));
        Assert.EndsWith(
            folds ? $"\nnot unpacked: its entry 2 ('{named}') has a name this system takes for that of another of its entries" : "\nfiles: 2, 2 bytes",
            result.Text,
            StringComparison.Ordinal);
    }

    /// <summary>A name longer than the system holds, a file's or a directory's, refuses the whole and is said as that, cut and with no place named.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("/a.txt")]
    public async Task WebDownload_Unpack_ANameTooLongForTheSystem_RefusesTheWhole(string below)
    {
        var (path, said) = await NotUnpackedAsync(Packed("tar", ("a.txt", "1"), (new string('n', 300) + below, "2")));

        Assert.Equal($"its entry 2 ('{(below.Length == 0 ? new string('n', WebFileName.MostOfAName) : "a.txt")}') has a name this system holds no entry by", said);
        Assert.Equal([path], Kept());
    }

    /// <summary>A directory of a zip that holds bytes is neither a directory nor a file: counted, never made without them.</summary>
    [Fact]
    public async Task WebDownload_Unpack_ADirectoryWithBytes_IsCounted()
    {
        await IgnoredAsync();
        using var packed = new MemoryStream();

        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var into = zip.CreateEntry("a/").Open();
            into.Write("bytes"u8);
        }

        var result = await Call(Downloading(new WebEndpoint(_ => Gives(packed.ToArray(), "application/zip"))), AgentTools.WebDownload, ("url", "https://example.com/a.zip"), ("unpack", true));

        Assert.EndsWith("\nfiles: 0, 0 bytes\nnot made: 1 entry(ies) of a kind not read here", result.Text, StringComparison.Ordinal);
    }

    /// <summary>A disk with no room for what the archive holds refuses it: the folder gone, the archive kept, and the run goes on.</summary>
    [Fact]
    public async Task WebDownload_Unpack_ADiskWithNoRoom_TakesTheFolderAway_AndTheRunGoesOn()
    {
        var files = new WithinFolders(_harness.FileSystem, () => throw new IOException(FullDownloads.Said, OperatingSystem.IsWindows() ? WindowsHolds.HResultOf(112) : UnixErrors.NoRoom));

        var (path, said) = await NotUnpackedAsync(Packed("zip", ("a/b.txt", "b"), ("c.txt", "c")), files);

        Assert.Equal("the disk has no room for what it holds", said);
        Assert.Equal([path], Kept());
    }

    /// <summary>A stop as an archive is unpacked ends the call as the stop it is, and takes away what was made of it.</summary>
    [Fact]
    public async Task WebDownload_Unpack_Stopped_LeavesTheArchiveAlone()
    {
        await IgnoredAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var runtime = Downloading(new WebEndpoint(_ => Gives(Packed("zip", ("a.txt", "a"), ("b.txt", "b")), "application/zip")), files: new WithinFolders(_harness.FileSystem, stop.Cancel));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.RunAsync(Request("call_1", AgentTools.WebDownload, ("url", "https://example.com/a.zip"), ("unpack", true)), stop.Token));

        Assert.EndsWith("-a.zip", Assert.Single(Kept()), StringComparison.Ordinal);
    }

    /// <summary>A file kept already is unpacked by its place, nothing asked of the web, each time into a new folder; no other place is taken.</summary>
    [Fact]
    public async Task WebDownload_Unpack_AFileKeptAlready_ByItsPlaceAlone()
    {
        await IgnoredAsync();
        var endpoint = new WebEndpoint(_ => Gives(Packed("tgz", ("a.txt", "alpha")), "application/gzip"));
        var runtime = Downloading(endpoint);
        Task<AgentToolCallResult> Unpack(string at) => Call(runtime, AgentTools.WebDownload, ("path", at), ("unpack", true));
        var path = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.tgz")));

        Assert.Equal($"unpacked: {path}-files\nfiles: 1, 5 bytes", (await Unpack(path)).Text);
        Assert.Equal($"unpacked: {path}-files-2\nfiles: 1, 5 bytes", (await Unpack(path)).Text);
        Assert.Equal(["a.txt"], FilesIn(path + "-files-2"));

        foreach (var other in new[] { Path.Combine(path + "-files", "a.txt"), path + "-files", Path.Combine(Downloads, RunDownloads.OwnerFileName), path + "0" })
        {
            var refused = await Unpack(other);
            Assert.Equal((false, false, $"'{other}' is no file web_download kept in this run's '{Downloads}'. Nothing was unpacked."), (refused.Ok, refused.Ran, refused.Text));
        }

        Assert.Single(endpoint.Asked);
        Assert.Equal(3, Kept().Length);
    }

    /// <summary>An address or a kept file's place, never both and never neither, and a place only to be unpacked.</summary>
    [Fact]
    public async Task WebDownload_TakesAnAddressOrAKeptFile_AndNoOther()
    {
        await IgnoredAsync();
        var endpoint = new WebEndpoint(_ => Gives(Archive, "application/zip"));
        var runtime = Downloading(endpoint);

        Assert.StartsWith("give either url, the file to download, or path, a file web_download kept already; web_download takes url? (string), unpack? (boolean), path? (string)", (await Call(runtime, AgentTools.WebDownload)).Text, StringComparison.Ordinal);
        Assert.StartsWith("give either url", (await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a"), ("path", "a"), ("unpack", true))).Text, StringComparison.Ordinal);
        Assert.StartsWith("path is a file kept already, so it is taken with unpack: true; ", (await Call(runtime, AgentTools.WebDownload, ("path", "a"))).Text, StringComparison.Ordinal);
        Assert.StartsWith("path is a file kept already", (await Call(runtime, AgentTools.WebDownload, ("path", "a"), ("unpack", false))).Text, StringComparison.Ordinal);
        Assert.Empty(endpoint.Asked);
    }

    /// <summary>A folder the step's restrictions keep from the agent is not made: its path would be no answer.</summary>
    [Fact]
    public async Task WebDownload_Unpack_AFolderTheAgentMayNotRead_IsNotMade()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Packed("zip", ("a.txt", "a")), "application/zip")), restrictions: ["Read(**/*-files)"]);

        var path = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip")));
        var refused = await Call(runtime, AgentTools.WebDownload, ("path", path), ("unpack", true));

        Assert.False(refused.Ok);
        Assert.Equal("Read(**/*-files)", Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);
        Assert.Equal([path], Kept());
    }

    /// <summary>A folder a process ended as it filled is taken away, its mark with it, by the next download or the deletion, never while another of the run's writes; one filled whole stays.</summary>
    [Fact]
    public async Task WhatAKilledUnpackingLeft_IsTakenAwayByTheNext_NeverWhileAnotherWrites()
    {
        await IgnoredAsync();
        var downloads = RunDownloads.OfRun(_main, "r1", Made);
        var path = PathIn(await Call(Downloading(new WebEndpoint(_ => Gives(Packed("zip", ("a.txt", "a")), "application/zip"))), AgentTools.WebDownload, ("url", "https://example.com/a.zip"), ("unpack", true)));
        var half = path + "-files-2";
        var mark = Path.Combine(Downloads, "unpack-" + Path.GetFileName(half));
        void Leave()
        {
            Directory.CreateDirectory(Path.Combine(half, "deep"));
            File.WriteAllText(Path.Combine(half, "deep", "b"), "b");
            File.WriteAllText(mark, string.Empty);
        }

        Leave();

        using (downloads.Take(_harness.FileSystem))
        {
            Assert.Equal(new[] { path, path + "-files" }, Kept().Order(StringComparer.Ordinal));
            Leave();

            using (downloads.Take(_harness.FileSystem))
            {
                Assert.True(File.Exists(mark) && Directory.Exists(half));
            }
        }

        Assert.True(downloads.KeptAtDeletion(_harness.FileSystem));
        Assert.Equal(new[] { path, path + "-files" }, Kept().Order(StringComparer.Ordinal));
    }

    /// <summary>A name as long as a file system holds is cut for the folder's ending and its mark to fit; a name another is filling is passed over.</summary>
    [Fact]
    public async Task AFolderBesideAFile_IsNamedWithinWhatAFileSystemHolds_AndNeverSharesOne()
    {
        var file = new string('n', 255);
        using var held = RunDownloads.OfRun(_main, "r1", Made).Take(_harness.FileSystem);

        var (outer, inner) = await RunDownloads.FolderBesideAsync(held.Directory, file, _ => { }, async _ =>
            (await RunDownloads.FolderBesideAsync(held.Directory, file, _ => { }, _ => Task.FromResult(0))).Name);

        Assert.Equal((new string('n', 242) + "-files", new string('n', 240) + "-files-2"), (outer, inner));
        Assert.Equal(new[] { inner, outer }.Order(StringComparer.Ordinal), Kept().Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
    }

    /// <summary>Asks for <paramref name="bytes"/> to be downloaded and unpacked, and gives the file kept and why it was not unpacked.</summary>
    private async Task<(string Path, string Why)> NotUnpackedAsync(byte[] bytes, IFileSystem? files = null)
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(bytes, "application/octet-stream")), files: files);

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/got"), ("unpack", true));

        const string Not = "not unpacked: ";
        var last = result.Text.Split('\n')[^1];
        Assert.StartsWith(Not, last, StringComparison.Ordinal);

        return (PathIn(result), last[Not.Length..]);
    }

    private static string[] FilesIn(string folder)
        => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)];

    /// <summary>An archive of <paramref name="entries"/>, a directory where one holds no text; each file's mode lets it be run.</summary>
    private static byte[] Packed(string kind, params (string Name, string? Text)[] entries)
    {
        using var packed = new MemoryStream();

        if (kind == "zip")
        {
            using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, text) in entries)
                {
                    var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                    entry.ExternalAttributes = (text is null ? 0x41ED : 0x81ED) << 16;
                    using var into = entry.Open();
                    into.Write(Encoding.UTF8.GetBytes(text ?? string.Empty));
                }
            }

            return packed.ToArray();
        }

        using (var tar = new TarWriter(packed, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (name, text) in entries)
            {
                var entry = new PaxTarEntry(text is null ? TarEntryType.Directory : TarEntryType.RegularFile, name) { Mode = (UnixFileMode)0x1ED };

                if (text is not null)
                {
                    entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text));
                }

                tar.WriteEntry(entry);
            }
        }

        return kind == "tar" ? packed.ToArray() : Gzipped(packed.ToArray());
    }

    private const int SizeAt = 124;

    /// <summary>A tar of one header and its end, whose field at <paramref name="at"/> is a number of bytes: <paramref name="top"/>, then <paramref name="value"/>.</summary>
    private static byte[] Header(char kind, int at, byte top, long value = -1)
    {
        var tar = new byte[2048];
        var block = tar.AsSpan(0, 512);
        "a"u8.CopyTo(block);
        "0000644\0"u8.CopyTo(block[100..]);
        "0000000\0"u8.CopyTo(block[108..]);
        "0000000\0"u8.CopyTo(block[116..]);
        "00000000000\0"u8.CopyTo(block[SizeAt..]);
        "00000000000\0"u8.CopyTo(block[136..]);
        block.Slice(at, 12).Clear();
        block[at] = 0x80;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(block[(at + 4)..], value);
        block[at + 4] = top;
        block[156] = (byte)kind;
        "ustar\0"u8.CopyTo(block[257..]);
        "00"u8.CopyTo(block[263..]);
        block.Slice(148, 8).Fill((byte)' ');
        var sum = 0;

        foreach (var one in block)
        {
            sum += one;
        }

        Encoding.ASCII.GetBytes(Convert.ToString(sum, 8).PadLeft(6, '0') + "\0 ").CopyTo(block[148..]);

        return tar;
    }

    private static byte[] Gzipped(byte[] bytes)
    {
        using var zipped = new MemoryStream();

        using (var into = new GZipStream(zipped, CompressionLevel.Optimal, leaveOpen: true))
        {
            into.Write(bytes);
        }

        return zipped.ToArray();
    }

    /// <summary><paramref name="bytes"/> with one bit turned, <paramref name="after"/> bytes past where <paramref name="there"/> begins.</summary>
    private static byte[] Changed(byte[] bytes, ReadOnlySpan<byte> there, int after)
    {
        bytes[bytes.AsSpan().IndexOf(there) + after] ^= 1;

        return bytes;
    }

    /// <summary>A file system that does <paramref name="met"/> once a file is to be made in a folder below a run's downloads, before it is.</summary>
    private sealed class WithinFolders(IFileSystem inner, Action met) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => directory.Contains(".downloads", StringComparison.Ordinal) ? HeldDirectory.Hold(new Native(directory, met), anchor, directory, make, asked) : base.Hold(anchor, directory, make, asked);

        private sealed class Native(string downloads, Action met) : PassThroughNative
        {
            public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
            {
                if (Path.GetDirectoryName(path) != downloads)
                {
                    met();
                }

                return base.CreateFile(parent, name, path, ownersAlone);
            }
        }
    }
}
