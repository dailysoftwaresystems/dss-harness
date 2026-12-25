using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A file system whose files written as they grow that <paramref name="unwritable"/> names, by their paths, cannot be: each
/// will not open where <paramref name="writes"/> is null, else takes that many writes and fails every one after them, its
/// closing too, as a file on a disk that fills - or, where <paramref name="unclosed"/>, takes every write and fails as it is
/// closed alone, as one whose last writes the system could not put down; and, where <paramref name="unmade"/>, the directory
/// of one cannot be made.
/// Every other is written as <paramref name="inner"/> writes it.
/// </summary>
/// <param name="inner">The file system every other file is written through.</param>
/// <param name="unwritable">Whether a file, by its path, is one that cannot be written.</param>
/// <param name="why">What each failure raises.</param>
/// <param name="writes">How many writes of such a file are taken first; null where it will not open.</param>
/// <param name="unmade">Whether no directory can be made.</param>
/// <param name="unclosed">Whether such a file is written whole, and its closing alone fails.</param>
internal sealed class UnwritableFiles(IFileSystem inner, Func<string, bool> unwritable, Exception why, int? writes = null, bool unmade = false, bool unclosed = false)
    : PassThroughFileSystem(inner)
{
    public override void CreateDirectory(string path)
    {
        if (unmade)
        {
            throw why;
        }

        base.CreateDirectory(path);
    }

    public override Stream OpenToWrite(string path)
        => !unwritable(path) ? base.OpenToWrite(path)
            : unclosed ? new Filled(base.OpenToWrite(path), int.MaxValue, why, unclosed)
            : writes is { } taken ? new Filled(base.OpenToWrite(path), taken, why, unclosed)
            : throw why;

    /// <summary>
    /// A file that takes <paramref name="writes"/> writes, and fails each after them and every flush from then on; where
    /// <paramref name="unclosed"/>, its closing too, the file let go of all the same.
    /// </summary>
    private sealed class Filled(Stream inner, int writes, Exception why, bool unclosed) : Stream
    {
        private int _taken;
        private bool _full;
        private bool _closed;

        public override bool CanRead => false;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_full || _taken++ >= writes)
            {
                _full = true;
                throw why;
            }

            inner.Write(buffer, offset, count);
        }

        public override void Flush()
        {
            if (_full)
            {
                throw why;
            }

            inner.Flush();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            var closing = disposing && !_closed;

            if (closing)
            {
                _closed = true;
                inner.Dispose();
            }

            base.Dispose(disposing);

            if (closing && unclosed)
            {
                throw why;
            }
        }
    }
}
