using System.Globalization;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Reads git's batch answers (<c>git cat-file --batch</c>) in order, from <paramref name="output"/> - the answer held whole,
/// or the file git wrote it to, read a piece at a time - its bytes carried one to a character: for each object asked
/// about, its header, then as many bytes as the header names, then a line break; or one line saying it names nothing.
/// The one reading of them.
/// </summary>
/// <param name="output">The answer, its bytes carried one to a character.</param>
internal sealed class GitBatchAnswers(TextReader output)
{
    /// <summary>How many characters of an object's bytes are read at a time, however many a reader asks for.</summary>
    internal const int Block = 64 * 1024;

    /// <summary>Where the line break that ends an object's bytes is read to.</summary>
    private readonly char[] _end = new char[1];

    /// <summary>
    /// The next object's type and how many bytes it holds, or <see langword="null"/> when it names nothing; its bytes come
    /// next, read by <see cref="NextWholeAsync"/>, <see cref="StreamAsync"/> or <see cref="SkipAsync"/>. A size is read as
    /// the whole number git writes, whatever it is, so an object past what one text holds is never taken for none.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="HarnessException">git answered for fewer objects than it was asked about.</exception>
    public async ValueTask<(string Type, long Size)?> NextAsync(CancellationToken cancellationToken)
    {
        // A header never holds a line break: its name is an id, or a name git was handed on one line.
        var header = (await output.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? throw Short()).Split(' ');

        // '<object id> <type> <size>', the id whole as git names an object (GitObjectId.IsWhole); anything else - '<name>
        // missing', '<name> ambiguous' - names nothing, and has no content after it.
        if (header is not [var id, var type, var bytes] || !GitObjectId.IsWhole(id) || bytes.Length == 0 || !bytes.All(char.IsAsciiDigit))
        {
            return null;
        }

        return long.TryParse(bytes, NumberStyles.None, CultureInfo.InvariantCulture, out var size)
            ? (type, size)
            : throw new HarnessException(HarnessExit.CommandFailed, $"git cat-file answered an object of {bytes} bytes, more than any file holds.");
    }

    /// <summary>
    /// The next object's type and its bytes whole, or <see langword="null"/> when it names nothing: for an answer held
    /// whole, whose objects are each no longer than it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="HarnessException">git answered for fewer objects, or with fewer bytes, than it said.</exception>
    public async ValueTask<(string Type, string Content)?> NextWholeAsync(CancellationToken cancellationToken)
    {
        if (await NextAsync(cancellationToken).ConfigureAwait(false) is not { } header)
        {
            return null;
        }

        var (type, size) = header;

        // An answer held whole holds no object longer than itself, and a text holds no more than this.
        var content = new char[size <= Array.MaxLength ? size : throw Short()];
        var read = 0;

        while (read < content.Length)
        {
            var got = await output.ReadBlockAsync(content.AsMemory(read), cancellationToken).ConfigureAwait(false);
            read += got > 0 ? got : throw Short();
        }

        await EndAsync(cancellationToken).ConfigureAwait(false);
        return (type, new string(content));
    }

    /// <summary>
    /// Hands <paramref name="each"/> the <paramref name="size"/> bytes of the object whose header <see cref="NextAsync"/>
    /// just read, as a stream that reads them from the answer as it is read - <see cref="Block"/> characters at a time at
    /// most, so the object costs a buffer, never its size - and skips what it left unread.
    /// </summary>
    /// <param name="size">How many bytes the header named.</param>
    /// <param name="each">Handed the object's bytes, to read as far as it needs.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="HarnessException">git answered with fewer bytes than it said.</exception>
    public async Task StreamAsync(long size, Func<Stream, Task> each, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        ArgumentNullException.ThrowIfNull(each);

        var content = new ObjectBytes(output, size);

        await each(content).ConfigureAwait(false);
        await content.SkipRestAsync(cancellationToken).ConfigureAwait(false);
        await EndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Skips the <paramref name="size"/> bytes of the object whose header <see cref="NextAsync"/> just read.</summary>
    /// <param name="size">How many bytes the header named.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="HarnessException">git answered with fewer bytes than it said.</exception>
    public Task SkipAsync(long size, CancellationToken cancellationToken) => StreamAsync(size, _ => Task.CompletedTask, cancellationToken);

    /// <summary>Reads the line break that ends an object's bytes.</summary>
    private async ValueTask EndAsync(CancellationToken cancellationToken)
    {
        if (await output.ReadAsync(_end, cancellationToken).ConfigureAwait(false) != 1 || _end[0] != '\n')
        {
            throw Short();
        }
    }

    /// <summary>The failure of an answer that ends before what it said.</summary>
    private static HarnessException Short() => new(HarnessExit.CommandFailed, "git cat-file answered with less than it said it would.");

    /// <summary>
    /// An object's bytes, read from the answer as they are read, each character one byte: <see cref="Block"/> characters at
    /// a time at most, into one buffer of the largest read asked for. Read only, forward only; what is left unread is
    /// skipped by <see cref="SkipRestAsync"/>, whether or not the reader closed the stream.
    /// </summary>
    private sealed class ObjectBytes(TextReader output, long size) : Stream
    {
        /// <summary>How many of the object's bytes are not yet read.</summary>
        private long _left = size;

        /// <summary>The characters read, before they are carried to bytes.</summary>
        private char[] _chars = [];

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var wanted = Wanted(buffer.Length);
            return wanted == 0 ? 0 : Carried(output.Read(_chars, 0, wanted), buffer);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var wanted = Wanted(buffer.Length);
            return wanted == 0 ? 0 : Carried(await output.ReadAsync(_chars.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false), buffer.Span);
        }

        /// <summary>Reads to the object's end what was left unread, through the stream's own buffer.</summary>
        public async Task SkipRestAsync(CancellationToken cancellationToken)
        {
            while (Wanted(Block) is var wanted and > 0)
            {
                _left -= Got(await output.ReadAsync(_chars.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false));
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>How many characters the next read takes for a buffer of <paramref name="room"/>: no more than it holds, what is left, or a block; the buffer grown to it.</summary>
        private int Wanted(int room)
        {
            var wanted = (int)Math.Min(Math.Min(room, _left), Block);

            if (_chars.Length < wanted)
            {
                _chars = new char[wanted];
            }

            return wanted;
        }

        /// <summary>Carries the <paramref name="got"/> characters read to <paramref name="buffer"/>, one byte each.</summary>
        private int Carried(int got, Span<byte> buffer)
        {
            _left -= Got(got);

            for (var at = 0; at < got; at++)
            {
                buffer[at] = (byte)_chars[at];
            }

            return got;
        }

        /// <summary><paramref name="got"/>, where the answer gave any: one that ends inside an object's bytes is short.</summary>
        private static int Got(int got) => got > 0 ? got : throw Short();
    }
}
