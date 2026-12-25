using System.Collections.Concurrent;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, counting the bytes written to and read from each file, by the file's name: what one change of a
/// run writes, and what a reader of it reads, whichever of its directories the file is in.
/// </summary>
/// <remarks>
/// A whole write is counted as it is written (<see cref="IFileSystem.WriteAtomic"/>), a read as it is given
/// (<see cref="IFileSystem.OpenRead"/>) - with the largest single read of it, the most bytes one read asked for at once -
/// and a log's lines as they are appended and its bytes as its writer reads them back
/// (<see cref="IFileSystem.OpenForAppend"/>).
/// </remarks>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class CountedFiles(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private readonly ConcurrentDictionary<string, long> _read = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _written = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, long> _spans = new(StringComparer.Ordinal);

    /// <summary>How many bytes were read from each file read, by its name.</summary>
    public IReadOnlyDictionary<string, long> Reads => _read;

    /// <summary>How many bytes were written to each file written, by its name.</summary>
    public IReadOnlyDictionary<string, long> Writes => _written;

    /// <summary>How many bytes were read from the files named <paramref name="name"/>.</summary>
    /// <param name="name">A file's name, its directory left out.</param>
    public long ReadFrom(string name) => _read.GetValueOrDefault(name);

    /// <summary>
    /// The most bytes one read of the files named <paramref name="name"/> asked for at once: the largest single read, the
    /// buffer its reader read into - never what the reader held of it, which no count of reads tells.
    /// </summary>
    /// <param name="name">A file's name, its directory left out.</param>
    public long MostAskedOf(string name) => _spans.GetValueOrDefault(name);

    /// <summary>How many bytes were written to the files named <paramref name="name"/>.</summary>
    /// <param name="name">A file's name, its directory left out.</param>
    public long WrittenTo(string name) => _written.GetValueOrDefault(name);

    /// <summary>Counts from nothing again.</summary>
    public void Forget()
    {
        _read.Clear();
        _written.Clear();
        _spans.Clear();
    }

    public override Stream OpenRead(string path) => new Counted(base.OpenRead(path), this, Path.GetFileName(path));

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        => base.WriteAtomic(path, stream => write(new Counted(stream, this, Path.GetFileName(path))), cancellationToken);

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        => base.WriteAtomicIntoExisting(path, stream => write(new Counted(stream, this, Path.GetFileName(path))), cancellationToken);

    public override void PutOnDisk(Stream written) => base.PutOnDisk(written is Counted counted ? counted.Inner : written);

    public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
    {
        Wrote(Path.GetFileName(path), contents.Length);
        return base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);
    }

    public override IAppendFile OpenForAppend(string path) => new Appended(base.OpenForAppend(path), this, Path.GetFileName(path));

    private void Gave(string name, long bytes) => _read.AddOrUpdate(name, bytes, (_, before) => before + bytes);

    private void Asked(string name, long bytes) => _spans.AddOrUpdate(name, bytes, (_, before) => Math.Max(before, bytes));

    private void Wrote(string name, long bytes) => _written.AddOrUpdate(name, bytes, (_, before) => before + bytes);

    /// <summary>A file open to be read or written whole, each read and write of it counted.</summary>
    private sealed class Counted(Stream inner, CountedFiles files, string name) : Stream
    {
        /// <summary>The file itself.</summary>
        public Stream Inner => inner;

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            files.Asked(name, buffer.Length);
            var read = inner.Read(buffer);
            files.Gave(name, read);
            return read;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            files.Wrote(name, buffer.Length);
        }

        public override void Flush() => inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>A log open for its writer, each line appended and each byte read back counted.</summary>
    private sealed class Appended(IAppendFile inner, CountedFiles files, string name) : IAppendFile
    {
        public long Length => inner.Length;

        public void ReadExactlyAt(long position, Span<byte> buffer)
        {
            inner.ReadExactlyAt(position, buffer);
            files.Gave(name, buffer.Length);
        }

        public void TruncateTo(long length) => inner.TruncateTo(length);

        public void AppendFlushed(ReadOnlySpan<byte> bytes)
        {
            inner.AppendFlushed(bytes);
            files.Wrote(name, bytes.Length);
        }

        public void Append(ReadOnlySpan<byte> bytes)
        {
            inner.Append(bytes);
            files.Wrote(name, bytes.Length);
        }

        public void Flush() => inner.Flush();

        public void Dispose() => inner.Dispose();
    }
}

/// <summary>
/// A list counting each of its items as a reader is handed one, walked or taken by its place: how many times a reader of
/// the list went over what it holds - once for a reader linear in it, once per other thing for one that reads it again
/// for each.
/// </summary>
/// <typeparam name="T">What the list holds.</typeparam>
/// <param name="items">What the list holds.</param>
internal sealed class CountedList<T>(IReadOnlyList<T> items) : IReadOnlyList<T>
{
    private int _handed;

    /// <summary>How many items a reader was handed, counting each again as it is handed again.</summary>
    public int Handed => Volatile.Read(ref _handed);

    public int Count => items.Count;

    public T this[int index]
    {
        get
        {
            Interlocked.Increment(ref _handed);
            return items[index];
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        foreach (var item in items)
        {
            Interlocked.Increment(ref _handed);
            yield return item;
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
