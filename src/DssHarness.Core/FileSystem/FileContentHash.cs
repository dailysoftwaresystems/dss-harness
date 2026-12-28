using System.Security.Cryptography;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What a file holds, as the one identity every part of the harness compares by.
/// </summary>
/// <param name="Length">The file's length in bytes.</param>
/// <param name="Content">Lowercase hex SHA-256 of its bytes.</param>
/// <remarks>
/// Content, never a timestamp. One host this tool serves has a wall clock that steps forward by
/// about 25 seconds every few seconds, and the steps reach file modification times, so a file
/// written after a marker can carry a stamp from before it. Equality of content carries the same
/// distortion on both sides and a clock cannot bend it.
/// </remarks>
public readonly record struct FileContent(long Length, string Content)
{
    /// <summary>What <paramref name="contents"/>, bytes already in hand, hold.</summary>
    /// <param name="contents">The bytes.</param>
    public static FileContent Of(ReadOnlySpan<byte> contents) => new(contents.Length, FileContentHash.Of(contents));
}

/// <summary>Hashing a file's bytes.</summary>
/// <remarks>
/// One implementation, because two would eventually disagree about what "the same file" means and
/// the two things that compare files here — a tree sync deciding what to transfer, and a test run
/// deciding whether its inputs held still — would then answer differently about one file.
/// </remarks>
public static class FileContentHash
{
    /// <summary>Reads <paramref name="path"/> and returns its length and content hash.</summary>
    /// <param name="fileSystem">Opens the file, so a test can substitute what reading one does.</param>
    /// <param name="path">The file to read.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <remarks>
    /// Read as bytes rather than as text: a hash of decoded text would call two files identical
    /// whenever they differ only in bytes no decoder keeps, and a corpus fixture is exactly such a
    /// file. Streamed rather than read whole, because a tree sync hashes every file in a repository.
    /// </remarks>
    public static async Task<FileContent> OfAsync(
        IFileSystem fileSystem,
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var stream = fileSystem.OpenRead(path);

        await using (stream.ConfigureAwait(false))
        {
            var content = await OfStreamAsync(stream, cancellationToken).ConfigureAwait(false);

            return new FileContent(stream.Length, content);
        }
    }

    /// <summary>The same hash, of bytes already in hand.</summary>
    /// <param name="contents">The bytes.</param>
    public static string Of(ReadOnlySpan<byte> contents) => Spelt(SHA256.HashData(contents));

    /// <summary>
    /// A hash of <see cref="ByteLength"/> bytes - one this takes, or one made of such hashes, as a sum of them is - spelt as
    /// every hash this gives is: lowercase hexadecimal, <see cref="Length"/> characters. The one place a digest is spelt
    /// from its bytes.
    /// </summary>
    /// <param name="hash">The hash's bytes.</param>
    /// <exception cref="ArgumentException"><paramref name="hash"/> is not <see cref="ByteLength"/> bytes.</exception>
    public static string Spelt(ReadOnlySpan<byte> hash)
        => hash.Length == ByteLength
            ? Convert.ToHexStringLower(hash)
            : throw new ArgumentException($"A hash is {ByteLength.ToString(System.Globalization.CultureInfo.InvariantCulture)} bytes, not {hash.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}.", nameof(hash));

    /// <summary>
    /// The same hash of bytes already in hand, as its <see cref="ByteLength"/> bytes, never spelt: for what compares or sums
    /// digests as bytes (a file's identity, a sum of entries), the one place the hash is taken.
    /// </summary>
    /// <param name="contents">The bytes.</param>
    public static byte[] BytesOf(ReadOnlySpan<byte> contents) => SHA256.HashData(contents);

    /// <summary>
    /// The same hash of what <paramref name="stream"/> holds from where it stands to its end, as its <see cref="ByteLength"/>
    /// bytes, never spelt: read a block at a time, never held whole.
    /// </summary>
    /// <param name="stream">The bytes. It is read to its end and left there, open: its caller owns it.</param>
    public static byte[] BytesOfStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return SHA256.HashData(stream);
    }

    /// <summary>The same hash, of <paramref name="text"/>'s UTF-8 bytes: the one digest of a text every key and record names.</summary>
    /// <param name="text">The text.</param>
    public static string OfText(string text) => Of(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>How many bytes a hash this gives is, before it is spelt: SHA-256's 32.</summary>
    public const int ByteLength = SHA256.HashSizeInBytes;

    /// <summary>How long a hash this gives is spelt: SHA-256's 32 bytes, two hexadecimal digits each - 64 characters.</summary>
    public const int Length = ByteLength * 2;

    /// <summary>
    /// How long a hash this gives is spelt cut to its first half (<see cref="HalfOf"/>): its first 16 bytes, 128 bits - a
    /// name of what was hashed as sure as the whole one, for a name that is kept short.
    /// </summary>
    public const int HalfLength = Length / 2;

    /// <summary>The characters a hash this gives is spelt in: lower-case hexadecimal digits.</summary>
    private const string Digits = "0123456789abcdef";

    /// <summary>The same characters in capitals, as <see cref="InCapitals"/> spells a hash.</summary>
    private static readonly string CapitalDigits = Digits.ToUpperInvariant();

    /// <summary>
    /// Whether <paramref name="text"/> is spelt as a hash this gives: SHA-256's 32 bytes in lowercase hex, <see cref="Length"/>
    /// characters - the one place a digest's shape is known, for a reader of a name, a record's field or a value made of one
    /// to ask.
    /// </summary>
    /// <param name="text">The text.</param>
    public static bool Spells(ReadOnlySpan<char> text) => text.Length == Length && SpellsPrefix(text);

    /// <summary>
    /// Whether <paramref name="text"/> is spelt as the first so many characters of a hash this gives: one to
    /// <see cref="Length"/> of the characters <see cref="Spells"/> takes - what a name made of a digest's first digits is
    /// told by (a step's key, <see cref="Orchestration.Flow.FlowInstanceId.IsKey"/>; a variant's copy key,
    /// <see cref="Build.VariantKey.IsCopyKey"/>; a temporary's digits, <see cref="TemporaryBeside.Is"/>; the hash an edit's
    /// written lines are kept by, <see cref="Agents.Runtime.GraphWrittenLines.Problem"/>), its reader asking
    /// for its own length beside, never spelling the digits again.
    /// </summary>
    /// <param name="text">The text.</param>
    public static bool SpellsPrefix(ReadOnlySpan<char> text) => text.Length is > 0 and <= Length && !text.ContainsAnyExcept(Digits);

    /// <summary>
    /// A hash this gives, <paramref name="digest"/>, spelt in capitals: the one way a name that is a digest in capitals is
    /// made (a lock's, <see cref="HeldDirectory.KeyOf"/>), which <see cref="SpellsInCapitals"/> tells again.
    /// </summary>
    /// <param name="digest">The hash, as this gives it.</param>
    /// <exception cref="ArgumentException"><paramref name="digest"/> is not spelt as a hash this gives.</exception>
    public static string InCapitals(string digest)
        => Spells(digest) ? digest.ToUpperInvariant() : throw new ArgumentException($"'{digest}' is not spelt as a digest.", nameof(digest));

    /// <summary>
    /// The first half of <paramref name="digest"/>, a hash this gives: its first <see cref="HalfLength"/> characters - the one
    /// place a digest is cut to half, for each name made so (a resolver's mark of a failure, a C# project's record and the
    /// share of its listing, a toolset's probe, a machine-wide lock).
    /// </summary>
    /// <param name="digest">The hash, as this gives it.</param>
    /// <exception cref="ArgumentException"><paramref name="digest"/> is not spelt as a hash this gives.</exception>
    public static string HalfOf(string digest)
        => Spells(digest) ? digest[..HalfLength] : throw new ArgumentException($"'{digest}' is not spelt as a digest.", nameof(digest));

    /// <summary>
    /// Whether <paramref name="text"/> is a hash this gives spelt in capitals, as <see cref="InCapitals"/> spells one: the
    /// same <see cref="Length"/> characters, each a capital of one <see cref="Spells"/> takes - the one place the shape of a
    /// name made so is known (a lock's, which a sweep tells among other files).
    /// </summary>
    /// <param name="text">The text.</param>
    public static bool SpellsInCapitals(ReadOnlySpan<char> text) => text.Length == Length && !text.ContainsAnyExcept(CapitalDigits);

    /// <summary>
    /// A hash this gives within a text, as a pattern reads it: a class of the characters <see cref="Spells"/> takes, as many
    /// times as it takes them - the same shape, from the same two constants, for a reader that finds digests among other
    /// words (<see cref="Build.ReportDigest.Pattern"/>) to build on, never to spell again.
    /// </summary>
    public static string Pattern { get; } = $"[{Digits}]{{{Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}";

    /// <summary>
    /// The first characters of a hash this gives within a text, as a pattern reads it: a class of the characters
    /// <see cref="SpellsPrefix"/> takes, one to <see cref="Length"/> times - for a reader that finds a digest's prefix among
    /// other words (a graph's handles in a prompt, <see cref="Codebase.CodebaseContextPack"/>; a node line's hash,
    /// <see cref="Codebase.GraphLines.Placed"/>) to build on, never to spell
    /// again, its own shortest asked beside.
    /// </summary>
    public static string PrefixPattern { get; } = $"[{Digits}]{{1,{Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}";

    /// <summary>
    /// The first <paramref name="digits"/> characters of a hash this gives as a pattern of file names spells them, which knows no count: one
    /// class of the characters <see cref="SpellsPrefix"/> takes for each - what a <c>.gitignore</c>'s rule of names made of a
    /// digest's first digits is built on (<see cref="TemporaryBeside.IgnoreRule"/>).
    /// </summary>
    /// <param name="digits">How many characters.</param>
    public static string NamePattern(int digits) => string.Concat(Enumerable.Repeat("[0-9a-f]", digits));

    /// <summary>
    /// The same hash, of what <paramref name="stream"/> holds from where it stands to its end: read a block at a time and
    /// taken into the hash as it is read, never held whole, so a stream of any length is hashed in the memory of one block.
    /// </summary>
    /// <param name="stream">The bytes. It is read to its end and left there, open: its caller owns it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>Lowercase hex SHA-256, as <see cref="Of(ReadOnlySpan{byte})"/> gives of the same bytes.</returns>
    public static async Task<string> OfStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return Spelt(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The same hash as <see cref="OfStreamAsync"/>, read without waiting, for a caller that does not wait: of what
    /// <paramref name="stream"/> holds from where it stands to its end, a block at a time, never held whole.
    /// </summary>
    /// <param name="stream">The bytes. It is read to its end and left there, open: its caller owns it.</param>
    /// <returns>Lowercase hex SHA-256, as <see cref="Of(ReadOnlySpan{byte})"/> gives of the same bytes.</returns>
    public static string OfStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        return Spelt(SHA256.HashData(stream));
    }

    /// <summary>
    /// The same hash, of the bytes <paramref name="write"/> writes, taken a little at a time as they are written: a record
    /// serialized straight into it is never held whole, as text or as bytes.
    /// </summary>
    /// <param name="write">Writes the bytes.</param>
    public static string Of(Action<Stream> write)
    {
        ArgumentNullException.ThrowIfNull(write);

        using var hash = Running();
        using (var sink = new Hashing(hash))
        {
            write(sink);
        }

        return hash.Content();
    }

    /// <summary>
    /// The same hash, taken of bytes as they come, a piece at a time - a file that crosses to another machine in pieces,
    /// never held whole - until <see cref="RunningHash.Content"/> says what they hash to together.
    /// </summary>
    public static RunningHash Running() => new();

    /// <summary>
    /// A stream over <paramref name="inner"/> whose bytes, as they are read of it or written to it, are taken into <paramref name="hash"/> too: the one way to
    /// know what a file holds of the same bytes that are parsed or written, never of a second read of it. It leaves <paramref name="inner"/> open.
    /// </summary>
    /// <param name="inner">Where the bytes are read from, or written to.</param>
    /// <param name="hash">What they are taken into.</param>
    public static Stream Through(Stream inner, RunningHash hash)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(hash);
        return new Hashing(hash, inner);
    }

    /// <summary>A stream that takes each byte into the hash, and on to the stream it stands before where there is one: read only through that one.</summary>
    private sealed class Hashing(RunningHash hash, Stream? inner = null) : Stream
    {
        public override bool CanRead => inner?.CanRead ?? false;

        public override bool CanSeek => false;

        public override bool CanWrite => inner?.CanWrite ?? true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner?.Write(buffer);
            hash.Append(buffer);
        }

        public override void Flush() => inner?.Flush();

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = (inner ?? throw new NotSupportedException()).Read(buffer);
            hash.Append(buffer[..read]);
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>
    /// The content hash of the file at <paramref name="path"/>, or null where it holds none; a path that cannot be looked
    /// at raises. A link holds the file it leads to, where it leads to one; a link to a directory, or to nothing, holds none.
    /// </summary>
    /// <param name="fileSystem">Looks at the path and opens the file.</param>
    /// <param name="path">The path.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static async Task<string?> OfFileAsync(IFileSystem fileSystem, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        return fileSystem.KindOf(path) switch
        {
            PathKind.File => (await OfAsync(fileSystem, path, cancellationToken).ConfigureAwait(false)).Content,
            // Where the links lead, never whether one is there: a link that leads nowhere is no file on any platform.
            PathKind.Link when fileSystem.KindOf(fileSystem.ResolveLinks(path)) == PathKind.File => (await OfAsync(fileSystem, path, cancellationToken).ConfigureAwait(false)).Content,
            _ => null,
        };
    }
}

/// <summary>
/// <see cref="FileContentHash"/>'s hash, taken of bytes appended a piece at a time: what they hash to together is what
/// <see cref="FileContentHash.Of(ReadOnlySpan{byte})"/> gives of the same bytes held whole.
/// </summary>
public sealed class RunningHash : IDisposable
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    /// <summary>Takes <paramref name="bytes"/> into the hash, after every piece taken before them.</summary>
    /// <param name="bytes">The next bytes.</param>
    public void Append(ReadOnlySpan<byte> bytes) => _hash.AppendData(bytes);

    /// <summary>What every piece taken hashes to together, lowercase hex; the hash then starts again, holding none.</summary>
    public string Content() => FileContentHash.Spelt(_hash.GetHashAndReset());

    /// <summary>What every piece taken so far hashes to together, lowercase hex; the hash goes on, holding them still.</summary>
    public string Current() => FileContentHash.Spelt(_hash.GetCurrentHash());

    /// <summary>
    /// What every piece taken hashes to together, as its <see cref="FileContentHash.ByteLength"/> bytes, never spelt; the hash
    /// then starts again, holding none.
    /// </summary>
    public byte[] Bytes() => _hash.GetHashAndReset();

    /// <inheritdoc/>
    public void Dispose() => _hash.Dispose();
}
