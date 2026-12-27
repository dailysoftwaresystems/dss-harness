using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Web;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// Unpacks an archive a stranger made - a zip, a tar, or a gz of a tar, told by its bytes and never by its name - into a new,
/// empty folder held as itself, a zip by .NET's own reader and a tar by <see cref="TarReading"/>. No program does it, so none decides where an entry goes: each name is
/// read part by part and made a part at a time below the folder held, through no link, for none is made. One whose name leads
/// out of the folder, or whose place another entry took, refuses the whole archive. No bound of its own is put on the size,
/// the count or the depth: what is written is written as it is read, and the disk alone has no room for it or has.
/// </summary>
internal static class ArchiveUnpacking
{
    /// <summary>The kinds read, as an answer names them.</summary>
    public const string KindsSaid = "zip, tar, or gz of a tar";

    /// <summary>How much of an entry is held at a time.</summary>
    private const int Piece = 81920;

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
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ArchiveRefusedException">It is no archive read here, is broken, or holds an entry no file is made of; what was made stays the caller's to take away.</exception>
    /// <exception cref="IOException">It could not be read, or what it holds could not be written.</exception>
    public static async Task<Unpacked> IntoAsync(Stream archive, HeldDirectory folder, CancellationToken cancellationToken)
    {
        var entries = await FormatAsync(archive, cancellationToken).ConfigureAwait(false) switch
        {
            Format.Zip => ZipAsync(archive, cancellationToken),
            Format.Tar => TarAsync(archive, cancellationToken),
            _ => TarInGzAsync(archive, cancellationToken),
        };

        return await MakeAllAsync(entries, folder, cancellationToken).ConfigureAwait(false);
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
                throw new ArchiveRefusedException(HeldDirectory.NoEntryNamed(ex)
                    ? $"its {Named(entry)} has a name this system holds no entry by"
                    : $"its {Named(entry)} could not be made here{(SystemsError(ex) is { } error ? $": {error}" : string.Empty)}", ex);
            }
        }

        return made;
    }

    /// <summary>What the system says of the error <paramref name="failure"/> carries, no place named; null where it carries no number of the system's.</summary>
    private static string? SystemsError(Exception failure)
    {
        // A failure of a kind of its own, or of the runtime's, has a number of the runtime's: read as the system's, it is another error.
        const int Windows = unchecked((int)0x80070000);
        var number = OperatingSystem.IsWindows() && (failure.HResult & ~0xFFFF) == Windows ? failure.HResult & 0xFFFF
            : !OperatingSystem.IsWindows() && failure.GetType() == typeof(IOException) && failure.HResult > 0 ? failure.HResult
            : 0;

        return number == 0 ? null : new Win32Exception(number).Message.TrimEnd('.');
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
            var length = 0L;

            while (entry.Give is { } give && await ReadAsync(async () => await give(piece, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false) is var read and > 0)
            {
                await file.WriteAsync(piece.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                length += read;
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
        var head = new byte[TarReading.Block];
        var read = await archive.ReadAtLeastAsync(head, TarReading.Block, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        archive.Position = 0;

        // A zip's first entry, or the end of one that holds none.
        if (head is [(byte)'P', (byte)'K', 3, 4, ..] or [(byte)'P', (byte)'K', 5, 6, ..])
        {
            return Format.Zip;
        }

        if (read == TarReading.Block && TarReading.IsHeader(head))
        {
            return Format.Tar;
        }

        if (head is not [0x1F, 0x8B, ..])
        {
            throw NotRead("none of them");
        }

        await using (var peeked = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true))
        {
            read = await ReadAsync(async () => await peeked.ReadAtLeastAsync(head, TarReading.Block, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }

        archive.Position = 0;

        return read == TarReading.Block && TarReading.IsHeader(head) ? Format.TarInGz : throw NotRead("a gz of something other than a tar");

        static ArchiveRefusedException NotRead(string what) => new($"what is unpacked is a {KindsSaid}, and by its bytes this is {what}");
    }

    /// <summary>The entries of the tar a gz holds, then the gz read to its own end: its checksum held, and its end met.</summary>
    /// <exception cref="ArchiveRefusedException">It is broken, cut short, or followed by something that is no gz.</exception>
    private static async IAsyncEnumerable<Entry> TarInGzAsync(Stream archive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var ended = new FollowedStream(archive, AfterGz);
        await using var unzipped = new GZipStream(ended, CompressionMode.Decompress);

        await foreach (var entry in TarAsync(unzipped, cancellationToken).ConfigureAwait(false))
        {
            yield return entry;
        }

        // The last bytes read are kept, where what follows a whole gz stands.
        var piece = new byte[Piece];
        var kept = 0;

        while (await ReadAsync(async () => await unzipped.ReadAsync(piece.AsMemory(kept), cancellationToken).ConfigureAwait(false)).ConfigureAwait(false) is var read and > 0)
        {
            var last = Math.Min(kept + read, GzEnd.Length);
            piece.AsSpan(kept + read - last, last).CopyTo(piece);
            kept = last;
        }

        if (!piece.AsSpan(0, kept).SequenceEqual(GzEnd))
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
            var read = new Entry(++number, entry.FullName, kind, null, Separators);

            if (kind == EntryKind.File && entry.IsEncrypted)
            {
                throw new ArchiveRefusedException($"its {Named(read)} is encrypted");
            }

            await using var data = kind == EntryKind.File ? await ReadAsync(() => entry.OpenAsync(cancellationToken)).ConfigureAwait(false) : null;

            yield return read with { Give = data is null ? null : data.ReadAsync };
        }
    }

    private static async IAsyncEnumerable<Entry> TarAsync(Stream archive, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var tar = new TarReading(archive);

        for (var number = 1; await tar.NextAsync(cancellationToken).ConfigureAwait(false) is { } entry; number++)
        {
            var kind = entry.Type switch
            {
                '0' or '7' or '\0' => entry.InPieces || (entry.Name is [.., '/'] && entry.Length > 0) ? EntryKind.Unread : entry.Name is [.., '/'] ? EntryKind.Directory : EntryKind.File,
                '1' => EntryKind.HardLink,
                '2' => EntryKind.Link,
                '3' or '4' or '6' => EntryKind.Device,
                '5' => EntryKind.Directory,
                _ => EntryKind.Unread,
            };

            yield return new Entry(number, entry.Name, kind, tar.ReadAsync, ['/']);
        }
    }

    /// <summary>
    /// What <paramref name="read"/> reads of the archive. Whatever its reader raises of a stranger's bytes is the archive's
    /// refusal, whichever kind it raises it as - but a stop, and a failure of the file it is read from. Only the reader is asked
    /// inside it. The reader's own words are left out: they may hold the archive's.
    /// </summary>
    internal static async Task<T> ReadAsync<T>(Func<Task<T>> read)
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
    /// <param name="Give">Reads some of its bytes, 0 at their end; null where it has none.</param>
    /// <param name="Separators">What parts its name.</param>
    internal sealed record Entry(int Number, string Name, EntryKind Kind, Func<Memory<byte>, CancellationToken, ValueTask<int>>? Give, char[] Separators);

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
}

/// <summary>An archive that is not unpacked for what it is, and why, as a clause: no archive read here, broken, or holding an entry no file is made of.</summary>
/// <param name="why">Why.</param>
/// <param name="met">What its reader raised; null where none did.</param>
internal sealed class ArchiveRefusedException(string why, Exception? met = null) : IOException(why, met);
