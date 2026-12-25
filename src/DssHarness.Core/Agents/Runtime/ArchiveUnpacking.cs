using System.ComponentModel;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Web;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// Unpacks an archive a stranger made - a zip, a tar, or a gz of a tar, told by its bytes and never by its name - into a new,
/// empty folder held as itself, by .NET's own readers. No program does it, so none decides where an entry goes: each name is
/// read part by part and made a part at a time below the folder held, through no link, for none is made. One whose name leads
/// out of the folder, or whose place another entry took, refuses the whole archive. No bound of its own is put on the size,
/// the count or the depth: what is written is written as it is read, and the disk alone has no room for it or has. A gz is
/// first written out as the tar it holds, so every tar is a file whose length is known, and a header that says more than the
/// file has left is refused before its reader makes room for it.
/// </summary>
internal static class ArchiveUnpacking
{
    /// <summary>The kinds read, as an answer names them.</summary>
    public const string KindsSaid = "zip, tar, or gz of a tar";

    /// <summary>How much of an entry is held at a time.</summary>
    private const int Piece = 81920;

    /// <summary>The bytes a tar is written in, each entry's header one of them.</summary>
    private const int TarBlock = 512;

    /// <summary>What names of Windows hold no letter of, beside the letters below a space.</summary>
    private const string NotOnWindows = "<>:\"|?*\\";

    /// <summary>What a gz is read to end with: its reader says nothing of one cut short, so its last bytes are looked for past its own.</summary>
    private static readonly byte[] GzEnd = "the gz before this one is whole."u8.ToArray();

    /// <summary>A gz of <see cref="GzEnd"/>, read after an archive's own as gz files one after another are.</summary>
    private static readonly byte[] AfterGz = Gzipped(GzEnd);

    private static readonly char[] Separators = ['/', '\\'];

    /// <summary>Unpacks <paramref name="archive"/> into <paramref name="folder"/>.</summary>
    /// <param name="archive">The archive, from its first byte, which can be read again from there.</param>
    /// <param name="folder">The folder, new and empty.</param>
    /// <param name="passing">Has a file written by its first and read by its second, and takes it away however either ends.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ArchiveRefusedException">It is no archive read here, is broken, or holds an entry no file is made of; what was made stays the caller's to take away.</exception>
    /// <exception cref="IOException">It could not be read, or what it holds could not be written.</exception>
    public static async Task<Unpacked> IntoAsync(Stream archive, HeldDirectory folder, Func<Func<Stream, Task>, Func<Stream, Task<Unpacked>>, Task<Unpacked>> passing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(passing);

        return await FormatAsync(archive, cancellationToken).ConfigureAwait(false) switch
        {
            Format.Zip => await MakeAllAsync(ZipAsync(archive, cancellationToken), folder, cancellationToken).ConfigureAwait(false),
            Format.Tar => await MakeAllAsync(TarAsync(archive, cancellationToken), folder, cancellationToken).ConfigureAwait(false),
            _ => await passing(
                tar => UnzipAsync(archive, tar, cancellationToken),
                tar => MakeAllAsync(TarAsync(tar, cancellationToken), folder, cancellationToken)).ConfigureAwait(false),
        };
    }

    /// <summary>Makes each entry of an archive in its turn.</summary>
    private static async Task<Unpacked> MakeAllAsync(IAsyncEnumerable<Entry> entries, HeldDirectory folder, CancellationToken cancellationToken)
    {
        var made = new Unpacked();
        var top = new Standing();
        var piece = new byte[Piece];

        await foreach (var entry in entries.ConfigureAwait(false))
        {
            var parts = Parts(entry);

            if (entry.Kind is not (EntryKind.File or EntryKind.Directory))
            {
                made.NotMade(entry.Kind);
                continue;
            }

            if (parts.Count == 0)
            {
                // The folder itself, as many a tar's first entry names it.
                if (entry.Kind == EntryKind.Directory)
                {
                    continue;
                }

                throw new ArchiveRefusedException($"its {Named(entry)} names no file");
            }

            if (parts.Any(IsNoNameOnWindows))
            {
                made.NotOnWindows(entry);

                if (OperatingSystem.IsWindows())
                {
                    continue;
                }
            }

            try
            {
                await MakeAsync(entry, parts, folder, top, made, piece, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && ex is not ArchiveRefusedException && !FileHolds.NoRoom(ex))
            {
                // The system names the place, and so the entry in the archive's own words, of any length: its error is said alone.
                throw new ArchiveRefusedException($"its {Named(entry)} could not be made here: {(ex is IOException ? new Win32Exception(ex.HResult & 0xFFFF).Message.TrimEnd('.') : "this process may not")}", ex);
            }
        }

        return made;
    }

    /// <summary>Makes one entry: each directory on its way held from the one before it, then the directory or the file it is.</summary>
    private static async Task MakeAsync(Entry entry, IReadOnlyList<string> parts, HeldDirectory folder, Standing standing, Unpacked made, byte[] piece, CancellationToken cancellationToken)
    {
        var at = folder;

        try
        {
            for (var index = 0; index < parts.Count - (entry.Kind == EntryKind.File ? 1 : 0); index++)
            {
                if (!standing.Below!.TryGetValue(parts[index], out var next))
                {
                    // Made under this very name by no entry: what stands there was, by a name this system takes for the same.
                    if (at.KindOf(parts[index]) != PathKind.None)
                    {
                        throw Shared(entry);
                    }

                    standing.Below.Add(parts[index], next = new Standing());
                }

                if (next.Below is null)
                {
                    throw Taken(entry);
                }

                standing = next;
                var below = at.Below(parts[index], make: true);

                if (at != folder)
                {
                    at.Dispose();
                }

                at = below;
            }

            if (entry.Kind != EntryKind.File)
            {
                return;
            }

            if (standing.Below!.ContainsKey(parts[^1]))
            {
                throw Taken(entry);
            }

            if (at.KindOf(parts[^1]) != PathKind.None)
            {
                throw Shared(entry);
            }

            standing.Below.Add(parts[^1], Standing.File);

            // Made new, with the mode of any new file: no entry's own right to be run is kept.
            using var file = at.CreateNew(parts[^1]);
            var sum = new Crc32();
            var length = 0L;

            while (entry.Data is { } data && await ReadAsync(async () => await data.ReadAsync(piece, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false) is var read and > 0)
            {
                await file.WriteAsync(piece.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                length += read;

                if (entry.Sum is not null)
                {
                    sum.Append(piece.AsSpan(0, read));
                }
            }

            if (entry.Sum is { } said && said != sum.Value)
            {
                throw new ArchiveRefusedException($"it is broken: its {Named(entry)} does not hold the bytes its checksum was made of");
            }

            made.File(length);
        }
        finally
        {
            if (at != folder)
            {
                at.Dispose();
            }
        }
    }

    /// <summary>
    /// The names of the way an entry's name spells below the folder, a <c>..</c> taken back from the ones before it. Whether it
    /// leaves the folder is asked with either system's separator and a drive's letter read as such, so an archive refused on
    /// one system is refused on each.
    /// </summary>
    /// <exception cref="ArchiveRefusedException">It leads out of the folder, or holds what no name does.</exception>
    private static List<string> Parts(Entry entry)
    {
        var drive = entry.Name is [var letter, ':', ..] && char.IsAsciiLetter(letter);

        if (drive || entry.Name is ['/' or '\\', ..] || Way(entry.Name, Separators) is null)
        {
            throw new ArchiveRefusedException($"its {Named(entry)} leads out of the folder it is unpacked into");
        }

        if (entry.Name.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArchiveRefusedException($"its {Named(entry)} has no name a file has");
        }

        return Way(entry.Name, entry.Separators)!;
    }

    private static List<string>? Way(string name, char[] separators)
    {
        var way = new List<string>();

        foreach (var part in name.Split(separators))
        {
            switch (part)
            {
                case "" or ".":
                    break;
                case ".." when way.Count == 0:
                    return null;
                case "..":
                    way.RemoveAt(way.Count - 1);
                    break;
                default:
                    way.Add(part);
                    break;
            }
        }

        return way;
    }

    /// <summary>Whether Windows holds no entry by <paramref name="name"/>: a letter it holds in none, an end it drops, or a device's name.</summary>
    private static bool IsNoNameOnWindows(string name)
        => name.Any(static letter => letter < ' ' || NotOnWindows.Contains(letter, StringComparison.Ordinal)) || name[^1] is '.' or ' ' || ConfinedPaths.DeviceStem(name) is not null;

    private static ArchiveRefusedException Taken(Entry entry) => new($"its {Named(entry)} goes where another of its entries stands already");

    private static ArchiveRefusedException Shared(Entry entry) => new($"its {Named(entry)} has a name this system takes for that of another of its entries");

    /// <summary>
    /// An entry as an answer names it: by its number, from 1, and what a file downloaded would be called by its name
    /// (<see cref="WebFileName.Kept"/>), for that name is a stranger's word, of any length.
    /// </summary>
    private static string Named(Entry entry) => WebFileName.Kept(entry.Name) is { Length: > 0 } name ? $"entry {entry.Number} ('{name}')" : $"entry {entry.Number}";

    /// <summary>What the archive is, by its bytes.</summary>
    /// <exception cref="ArchiveRefusedException">It is none read here.</exception>
    private static async Task<Format> FormatAsync(Stream archive, CancellationToken cancellationToken)
    {
        var head = new byte[TarBlock];
        var read = await archive.ReadAtLeastAsync(head, TarBlock, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        archive.Position = 0;

        // A zip's first entry, or the end of one that holds none.
        if (head is [(byte)'P', (byte)'K', 3, 4, ..] or [(byte)'P', (byte)'K', 5, 6, ..])
        {
            return Format.Zip;
        }

        if (read == TarBlock && IsTarHeader(head))
        {
            return Format.Tar;
        }

        if (head is not [0x1F, 0x8B, ..])
        {
            throw NotRead("none of them");
        }

        await using (var peeked = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true))
        {
            read = await ReadAsync(async () => await peeked.ReadAtLeastAsync(head, TarBlock, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }

        archive.Position = 0;

        return read == TarBlock && IsTarHeader(head) ? Format.TarInGz : throw NotRead("a gz of something other than a tar");

        static ArchiveRefusedException NotRead(string what) => new($"what is unpacked is a {KindsSaid}, and by its bytes this is {what}");
    }

    /// <summary>Writes the tar a gz holds to <paramref name="tar"/>, whole: its checksum held, and its end met.</summary>
    /// <exception cref="ArchiveRefusedException">It is broken, cut short, or followed by something that is no gz.</exception>
    private static async Task UnzipAsync(Stream archive, Stream tar, CancellationToken cancellationToken)
    {
        await using var ended = new FollowedStream(archive, AfterGz);
        await using var unzipped = new GZipStream(ended, CompressionMode.Decompress);

        // The last bytes read are held back, where what follows a whole gz stands.
        var piece = new byte[Piece];
        var held = 0;

        while (await ReadAsync(async () => await unzipped.ReadAsync(piece.AsMemory(held), cancellationToken).ConfigureAwait(false)).ConfigureAwait(false) is var read and > 0)
        {
            var last = Math.Min(held + read, GzEnd.Length);
            var whole = held + read - last;

            await tar.WriteAsync(piece.AsMemory(0, whole), cancellationToken).ConfigureAwait(false);
            piece.AsSpan(whole, last).CopyTo(piece);
            held = last;
        }

        if (!piece.AsSpan(0, held).SequenceEqual(GzEnd))
        {
            throw new ArchiveRefusedException("it does not read as an archive: its gz is cut short, or something that is no gz follows it");
        }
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

    private static async IAsyncEnumerable<Entry> ZipAsync(Stream archive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // What a zip made on Linux or macOS keeps of an entry's mode, in the high half of its attributes.
        const int Mode = 0xF000, Link = 0xA000, Directory = 0x4000, Regular = 0x8000;
        var number = 0;

        await using var zip = await ReadAsync(() => ZipArchive.CreateAsync(archive, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken)).ConfigureAwait(false);

        foreach (var entry in await ReadAsync(() => Task.FromResult(zip.Entries)).ConfigureAwait(false))
        {
            var kind = ((entry.ExternalAttributes >> 16) & Mode) switch
            {
                Link => EntryKind.Link,
                Directory => EntryKind.Directory,
                0 or Regular => entry.FullName is [.., '/' or '\\'] ? EntryKind.Directory : EntryKind.File,
                _ => EntryKind.Device,
            };

            if (kind == EntryKind.Directory && entry.Length > 0)
            {
                // A directory with bytes of its own is neither it nor a file: said, never made without them.
                kind = EntryKind.Unread;
            }

            // Every name in a zip is parted by '/'; one parted by '\' was made by a tool that parted it so on Windows.
            var read = new Entry(++number, entry.FullName, kind, null, kind == EntryKind.File ? entry.Crc32 : null, Separators);

            if (kind == EntryKind.File && entry.IsEncrypted)
            {
                throw new ArchiveRefusedException($"its {Named(read)} is encrypted");
            }

            await using var data = kind == EntryKind.File ? await ReadAsync(() => entry.OpenAsync(cancellationToken)).ConfigureAwait(false) : null;

            yield return read with { Data = data };
        }
    }

    private static async IAsyncEnumerable<Entry> TarAsync(Stream archive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var headers = new HeadersRead(archive);
        await using var tar = new TarReader(headers, leaveOpen: true);
        var number = 0;

        while (true)
        {
            headers.Reading = true;
            var entry = await ReadAsync(() => tar.GetNextEntryAsync(copyData: false, cancellationToken).AsTask()).ConfigureAwait(false);
            headers.Reading = false;

            if (entry is null)
            {
                break;
            }

            if (entry.EntryType is TarEntryType.GlobalExtendedAttributes)
            {
                // What is said of the entries after it, and no entry.
                continue;
            }

            // A file with holes is kept as its pieces, which .NET's reader does not put together.
            var pieces = entry is PaxTarEntry { ExtendedAttributes: { } attributes } && attributes.Keys.Any(static key => key.StartsWith("GNU.sparse.", StringComparison.Ordinal));
            var kind = entry.EntryType switch
            {
                TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile
                    => pieces || (entry.Name is [.., '/'] && entry.Length > 0) ? EntryKind.Unread : entry.Name is [.., '/'] ? EntryKind.Directory : EntryKind.File,
                TarEntryType.Directory => EntryKind.Directory,
                TarEntryType.SymbolicLink => EntryKind.Link,
                TarEntryType.HardLink => EntryKind.HardLink,
                TarEntryType.CharacterDevice or TarEntryType.BlockDevice or TarEntryType.Fifo => EntryKind.Device,
                _ => EntryKind.Unread,
            };

            yield return new Entry(++number, entry.Name, kind, entry.DataStream, null, ['/']);
        }

        if (!headers.Ended)
        {
            throw new ArchiveRefusedException("it is cut short: a tar ends with a block of zeros, and it has none");
        }
    }

    /// <summary>Whether <paramref name="block"/> is a tar's header: the sum it says of its own bytes, its sum's own read as spaces, is theirs.</summary>
    private static bool IsTarHeader(ReadOnlySpan<byte> block)
    {
        const int SumAt = 148, SumLength = 8;
        var (said, digits, sum) = (0, 0, 0);

        foreach (var digit in block.Slice(SumAt, SumLength))
        {
            if (digit is >= (byte)'0' and <= (byte)'7')
            {
                (said, digits) = ((said * 8) + digit - '0', digits + 1);
            }
            else if (digits > 0)
            {
                break;
            }
        }

        for (var index = 0; index < block.Length; index++)
        {
            sum += index is >= SumAt and < SumAt + SumLength ? ' ' : block[index];
        }

        return digits > 0 && said == sum;
    }

    /// <summary>
    /// What <paramref name="read"/> reads of the archive. Whatever its reader raises of a stranger's bytes is the archive's
    /// refusal, whichever kind it raises it as - but a stop, and a failure of the file it is read from. Only the reader is asked
    /// inside it. The reader's own words are left out: they may hold the archive's.
    /// </summary>
    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is EndOfStreamException || (!KnownCauses.FileFailureOrUntoldPlace(ex) && !KnownCauses.Stop(ex)))
        {
            throw new ArchiveRefusedException("it does not read as an archive: it is broken, or made in a way not read here", ex);
        }
    }

    /// <summary>What an archive is.</summary>
    private enum Format
    {
        Zip,
        Tar,
        TarInGz,
    }

    /// <summary>What was made at a place of the folder, by the names the entries spell: a directory, with what is below it, or a file.</summary>
    private sealed class Standing
    {
        public static readonly Standing File = new() { Below = null };

        /// <summary>What was made below it; null for a file.</summary>
        public Dictionary<string, Standing>? Below { get; private init; } = new(StringComparer.Ordinal);
    }

    /// <summary>What an entry of an archive is.</summary>
    internal enum EntryKind
    {
        /// <summary>A file.</summary>
        File,

        /// <summary>A directory.</summary>
        Directory,

        /// <summary>A symbolic link, which none is made of.</summary>
        Link,

        /// <summary>A file's content kept by the name of another entry, which none is made of.</summary>
        HardLink,

        /// <summary>A device or a pipe, which none is made of.</summary>
        Device,

        /// <summary>A kind .NET's reader does not make a file of.</summary>
        Unread,
    }

    /// <summary>An entry of an archive, its bytes to be read before the next.</summary>
    /// <param name="Number">Its number, from 1.</param>
    /// <param name="Name">Its name, as the archive gives it.</param>
    /// <param name="Kind">What it is.</param>
    /// <param name="Data">Its bytes; null where it has none.</param>
    /// <param name="Sum">The checksum the archive says of them, where nothing else holds them to one.</param>
    /// <param name="Separators">What parts its name.</param>
    internal sealed record Entry(int Number, string Name, EntryKind Kind, Stream? Data, uint? Sum, char[] Separators);

    /// <summary>What was made of an archive, and what was not.</summary>
    internal sealed class Unpacked
    {
        private int _links;
        private int _hardLinks;
        private int _devices;
        private int _unread;
        private int _notOnWindows;
        private Entry? _firstNotOnWindows;

        /// <summary>How many files were made.</summary>
        public int Files { get; private set; }

        /// <summary>The bytes they hold together.</summary>
        public long Bytes { get; private set; }

        /// <summary>What was not made, by count; null where everything was.</summary>
        public string? NotMadeSaid
        {
            get
            {
                string[] said =
                [
                    .. _links > 0 ? [ReportText.Counted(_links, "link")] : Array.Empty<string>(),
                    .. _hardLinks > 0 ? [$"{ReportText.Counted(_hardLinks, "file")} that only a hard link to another holds"] : Array.Empty<string>(),
                    .. _devices > 0 ? [ReportText.Counted(_devices, "device")] : Array.Empty<string>(),
                    .. _unread > 0 ? [$"{ReportText.Counted(_unread, "entry")} of a kind not read here"] : Array.Empty<string>(),
                ];

                return said.Length == 0 ? null : string.Join(", ", said);
            }
        }

        /// <summary>The entries whose name Windows holds none by, counted, the first named; null where there is none.</summary>
        public string? NotOnWindowsSaid => _firstNotOnWindows is null
            ? null
            : $"{ReportText.Counted(_notOnWindows, "entry")}, the first its {Named(_firstNotOnWindows)}{(OperatingSystem.IsWindows() ? ", not made" : string.Empty)}";

        internal void File(long length)
        {
            Files++;
            Bytes += length;
        }

        internal void NotOnWindows(Entry entry)
        {
            _notOnWindows++;
            _firstNotOnWindows ??= entry;
        }

        internal void NotMade(EntryKind kind)
        {
            switch (kind)
            {
                case EntryKind.Link:
                    _links++;
                    break;
                case EntryKind.HardLink:
                    _hardLinks++;
                    break;
                case EntryKind.Device:
                    _devices++;
                    break;
                default:
                    _unread++;
                    break;
            }
        }
    }

    /// <summary>
    /// A tar's file as its reader reads it, each header seen as it is given: one that says it is followed by more of the
    /// archive's own words than the file has left is refused there, before the reader makes room in memory for what it says;
    /// and whether the last one was the block of zeros a tar ends with.
    /// </summary>
    private sealed class HeadersRead(Stream tar) : Stream
    {
        /// <summary>Where a header says its size, and in how many bytes; and where it says what it is.</summary>
        private const int SizeAt = 124, SizeLength = 12, KindAt = 156;

        /// <summary>Whether what is read now is headers, and no entry's bytes.</summary>
        public bool Reading { get; set; }

        /// <summary>Whether the last block read was the tar's end.</summary>
        public bool Ended { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => tar.Length;

        public override long Position { get => tar.Position; set => tar.Position = value; }

        public override int Read(Span<byte> buffer)
        {
            var read = tar.Read(buffer);
            Seen(buffer[..read]);

            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await tar.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            Seen(buffer.Span[..read]);

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => tar.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void Seen(ReadOnlySpan<byte> block)
        {
            if (!Reading || block.Length != TarBlock)
            {
                return;
            }

            Ended = !block.ContainsAnyExcept((byte)0);

            // The kinds whose bytes their reader holds whole: what is said of the entry after it or of all, a long name, a long link.
            if (block[KindAt] is (byte)'x' or (byte)'g' or (byte)'L' or (byte)'K' && IsTarHeader(block) && SaysMoreThan(block.Slice(SizeAt, SizeLength), tar.Length - tar.Position))
            {
                throw new ArchiveRefusedException("it is broken: a header in it says more bytes than it has left");
            }
        }

        /// <summary>Whether the size a header says, in octal digits or, its first bit set, as a number of its bytes, is past <paramref name="left"/>.</summary>
        private static bool SaysMoreThan(ReadOnlySpan<byte> size, long left)
        {
            var binary = (size[0] & 0x80) != 0;
            UInt128 said = binary ? (UInt128)(size[0] & 0x7F) : 0;

            foreach (var one in binary ? size[1..] : size)
            {
                if (binary)
                {
                    said = (said << 8) | one;
                }
                else if (one is >= (byte)'0' and <= (byte)'7')
                {
                    said = (said << 3) | (uint)(one - '0');
                }
            }

            return said > (UInt128)left;
        }
    }

    /// <summary>What <paramref name="first"/> gives, which it leaves open, then <paramref name="then"/>.</summary>
    private sealed class FollowedStream(Stream first, byte[] then) : Stream
    {
        private int _given;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(Span<byte> buffer) => first.Read(buffer) is var read and > 0 ? read : Then(buffer);

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => await first.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is var read and > 0 ? read : Then(buffer.Span);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Then(Span<byte> buffer)
        {
            var given = Math.Min(buffer.Length, then.Length - _given);
            then.AsSpan(_given, given).CopyTo(buffer);
            _given += given;

            return given;
        }
    }

    /// <summary>The checksum a zip says of each entry's bytes, which .NET's reader does not hold them to.</summary>
    private struct Crc32
    {
        private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(static index =>
        {
            var value = (uint)index;

            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320;
            }

            return value;
        })];

        private uint _state;

        public readonly uint Value => _state;

        public void Append(ReadOnlySpan<byte> bytes)
        {
            var state = ~_state;

            foreach (var one in bytes)
            {
                state = Table[(byte)(state ^ one)] ^ (state >> 8);
            }

            _state = ~state;
        }
    }
}

/// <summary>An archive that is not unpacked for what it is, and why, as a clause: no archive read here, broken, or holding an entry no file is made of.</summary>
/// <param name="why">Why.</param>
/// <param name="met">What its reader raised; null where none did.</param>
internal sealed class ArchiveRefusedException(string why, Exception? met = null) : IOException(why, met);
