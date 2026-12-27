using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace DssHarness.Core.Codebase.ToolServers;

/// <summary>
/// How one message of a language's tool begins and ends among the bytes it is written in (<see cref="ToolProtocol"/>): what a
/// message is, is its protocol's. A tool may be written to by one framing and write by another, as TypeScript's
/// <c>tsserver</c> takes a line and answers under a header.
/// </summary>
public abstract class ToolFraming
{
    private ToolFraming()
    {
    }

    /// <summary>One message a line, ended by a line feed, as Dart's analyzer speaks both ways.</summary>
    public static ToolFraming Lines { get; } = new LineFraming();

    /// <summary>A header that gives the message's length in bytes (<c>Content-Length</c>), a blank line, and the message, as the language server protocol frames one.</summary>
    public static ToolFraming ContentLength { get; } = new HeaderFraming();

    /// <summary>The bytes of <paramref name="message"/>, one message's JSON, as they are written.</summary>
    /// <param name="message">The message, in UTF-8, holding no line feed.</param>
    public abstract byte[] Framed(ReadOnlySpan<byte> message);

    /// <summary>A reader of messages framed so, which hands on each once its last byte has arrived, however the bytes come in pieces.</summary>
    /// <param name="message">Handed each message's own bytes, which are the taker's to keep.</param>
    internal abstract Reader Read(Action<ReadOnlyMemory<byte>> message);

    /// <summary>What puts the messages of a stream of bytes together, a step a byte.</summary>
    internal abstract class Reader
    {
        /// <summary>Takes the bytes that arrived next.</summary>
        /// <param name="arrived">The bytes.</param>
        /// <exception cref="InvalidDataException">They are framed otherwise.</exception>
        public abstract void Take(ReadOnlySpan<byte> arrived);
    }

    private sealed class LineFraming : ToolFraming
    {
        public override byte[] Framed(ReadOnlySpan<byte> message) => [.. message, (byte)'\n'];

        internal override Reader Read(Action<ReadOnlyMemory<byte>> message) => new LineReader(message);
    }

    private sealed class LineReader(Action<ReadOnlyMemory<byte>> message) : Reader
    {
        /// <summary>What arrived of a line whose end has not.</summary>
        private ArrayBufferWriter<byte> _begun = new();

        public override void Take(ReadOnlySpan<byte> arrived)
        {
            while (arrived.IndexOf((byte)'\n') is >= 0 and var end)
            {
                _begun.Write(arrived[..end]);
                arrived = arrived[(end + 1)..];

                if (_begun.WrittenSpan[Ascii.Trim(_begun.WrittenSpan)].Length > 0)
                {
                    message(_begun.WrittenMemory);
                    _begun = new();
                }
                else
                {
                    _begun.ResetWrittenCount();
                }
            }

            _begun.Write(arrived);
        }
    }

    private sealed class HeaderFraming : ToolFraming
    {
        public override byte[] Framed(ReadOnlySpan<byte> message)
            => [.. Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"Content-Length: {message.Length}\r\n\r\n")), .. message];

        internal override Reader Read(Action<ReadOnlyMemory<byte>> message) => new HeaderReader(message);
    }

    private sealed class HeaderReader(Action<ReadOnlyMemory<byte>> message) : Reader
    {
        /// <summary>The field that gives a message's length, in any case.</summary>
        private const string Length = "Content-Length";

        /// <summary>What arrived of the header's line under way, its end left out.</summary>
        private readonly ArrayBufferWriter<byte> _line = new();

        /// <summary>The length the header under way gave; null where it gave none yet.</summary>
        private int? _length;

        /// <summary>Whether a line of a header was read, whose blank line ends it.</summary>
        private bool _heading;

        /// <summary>The message under way, once its header ended; null while a header is read.</summary>
        private byte[]? _body;

        private int _held;

        public override void Take(ReadOnlySpan<byte> arrived)
        {
            while (arrived.Length > 0)
            {
                if (_body is { } body)
                {
                    var taken = Math.Min(arrived.Length, body.Length - _held);
                    arrived[..taken].CopyTo(body.AsSpan(_held));
                    arrived = arrived[taken..];
                    _held += taken;
                    Ended();
                    continue;
                }

                if (arrived.IndexOf((byte)'\n') is not (>= 0 and var end))
                {
                    _line.Write(arrived);
                    return;
                }

                _line.Write(arrived[..end]);
                arrived = arrived[(end + 1)..];
                Heading(_line.WrittenSpan is [.. var line, (byte)'\r'] ? line : _line.WrittenSpan);
                _line.ResetWrittenCount();
            }
        }

        /// <summary>Takes a line of the header; a blank one ends it, and is nothing before one began, for a tool may end a message with a line of its own.</summary>
        private void Heading(ReadOnlySpan<byte> line)
        {
            if (line.IsEmpty)
            {
                if (_heading)
                {
                    _body = new byte[_length ?? throw new InvalidDataException($"a message's header gives no {Length}")];
                    (_heading, _length, _held) = (false, null, 0);
                    Ended();
                }

                return;
            }

            _heading = true;

            if (line.IndexOf((byte)':') is not (>= 0 and var colon))
            {
                throw new InvalidDataException($"what stands where a message's header does is none: '{Encoding.UTF8.GetString(line)}'");
            }

            if (Ascii.EqualsIgnoreCase(line[..colon], Length))
            {
                var value = line[(colon + 1)..].Trim((byte)' ');
                _length = Utf8Parser.TryParse(value, out int length, out var read) && read == value.Length && length >= 0
                    ? length
                    : throw new InvalidDataException($"a message's {Length} is no length: '{Encoding.UTF8.GetString(value)}'");
            }
        }

        /// <summary>Hands on the message under way once it is whole.</summary>
        private void Ended()
        {
            if (_body is { } whole && _held == whole.Length)
            {
                _body = null;
                message(whole);
            }
        }
    }
}
