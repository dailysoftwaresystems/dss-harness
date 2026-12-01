using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What a file holds, byte for byte, by its lines: a hash for each with the line feed that ends it, so two lines are told
/// equal or not however long they are, and neither the file nor a line of it is ever held whole.
/// </summary>
/// <param name="Content">Lowercase hex SHA-256 of all of it, as <see cref="FileContentHash"/> gives it.</param>
/// <param name="Lines">For each line, in order, the first half of its SHA-256; null where it holds a NUL, as no text in lines does.</param>
internal sealed record ContentLines(string Content, IReadOnlyList<UInt128>? Lines)
{
    /// <summary>Reads <paramref name="stream"/> from where it stands to its end, once and a block at a time.</summary>
    /// <param name="stream">The file. Its caller owns it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static ContentLines Of(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var whole = FileContentHash.Running();
        using var line = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var lines = new List<UInt128>();
        var block = new byte[64 * 1024];
        var (text, begun) = (true, false);

        void End()
        {
            lines.Add(BinaryPrimitives.ReadUInt128BigEndian(line.GetHashAndReset()));
            begun = false;
        }

        for (var read = stream.Read(block); read > 0; read = stream.Read(block))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var left = block.AsSpan(0, read);

            whole.Append(left);
            text = text && !left.Contains((byte)0);

            while (text && !left.IsEmpty)
            {
                var end = left.IndexOf((byte)'\n');

                line.AppendData(end < 0 ? left : left[..(end + 1)]);
                begun = true;

                if (end < 0)
                {
                    break;
                }

                End();
                left = left[(end + 1)..];
            }
        }

        if (begun)
        {
            End();
        }

        return new ContentLines(whole.Content(), text ? lines : null);
    }
}
