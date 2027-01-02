using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Git;

/// <summary>
/// The id git gives a file's bytes as they stand - the hash of <c>blob &lt;bytes&gt;\0</c> and the bytes, hex, lower case -,
/// told in this process: where all that is asked is whether a file still holds what an index lists, no git reads the tree
/// again, nor writes an object it has.
/// </summary>
internal static class GitBlobId
{
    /// <summary>The id of <paramref name="content"/> in a repository of SHA-1 ids.</summary>
    /// <param name="content">The bytes.</param>
    public static string Of(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        return Convert.ToHexStringLower(SHA1.HashData([.. Header(content.Length), .. content]));
    }

    /// <summary>
    /// The id of what <paramref name="content"/> holds, spelt in as many digits as <paramref name="like"/>, an id of the
    /// repository's: its ids are SHA-1's or SHA-256's. Null where it is neither, or the file's length moved while it was read.
    /// </summary>
    /// <param name="content">The file, opened at its start.</param>
    /// <param name="like">An id of the repository.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static string? Of(Stream content, string like, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(like);

        using var blob = new Blob(content, content.Length, cancellationToken);
        var id = like.Length switch
        {
            GitObjectId.Sha1Length => Convert.ToHexStringLower(SHA1.HashData(blob)),
            GitObjectId.Sha256Length => FileContentHash.OfStream(blob),
            _ => null,
        };

        return blob.IsWhole ? id : null;
    }

    /// <summary>What git hashes before a blob's bytes.</summary>
    private static byte[] Header(long length) => Encoding.ASCII.GetBytes($"blob {length.ToString(CultureInfo.InvariantCulture)}\0");

    /// <summary>What git hashes of a file: its header, by the length the file has as the reading begins, then the file's bytes, read as they are asked for.</summary>
    /// <param name="content">The file; its caller's to close.</param>
    /// <param name="length">The length it has as the reading begins.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private sealed class Blob(Stream content, long length, CancellationToken cancellationToken) : Stream
    {
        private readonly byte[] _header = Header(length);
        private int _said;
        private long _read;

        /// <summary>Whether as many of the file's bytes were read as its header says.</summary>
        public bool IsWhole => _read == length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_said < _header.Length)
            {
                var head = _header.AsSpan(_said, Math.Min(buffer.Length, _header.Length - _said));
                head.CopyTo(buffer);
                _said += head.Length;

                return head.Length;
            }

            var count = content.Read(buffer);
            _read += count;

            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
