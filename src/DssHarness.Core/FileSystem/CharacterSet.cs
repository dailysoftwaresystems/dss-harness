using System.Text;
using DssHarness.Core.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// What a tree's builds say of the character set its files are written in, where a file's bytes are neither UTF-8 nor UTF-16 by its mark: the one it is read in and written back in, or why none is told. The one place
/// a text is turned from such a set and into it.
/// </summary>
public sealed record CharacterSet
{
    private CharacterSet(string? name, string? untold)
    {
        Name = name;
        Untold = untold;
    }

    /// <summary>The set, by the name .NET has of it; null where none is told.</summary>
    public string? Name { get; }

    /// <summary>Why no set is told where no build names one: what is written in none is then UTF-8.</summary>
    internal const string Unnamed = "no build of its tree names the character set it is written in";

    /// <summary>Whether no build names a set, so a file that holds nothing but ASCII may take what is beyond it as UTF-8: never where several are named, or what they name is not known.</summary>
    internal bool IsUnnamed => Untold == Unnamed;

    /// <summary>Why <paramref name="given"/>, which holds a character beyond ASCII, is not written into a file whose set none is told of.</summary>
    /// <param name="given">The text given.</param>
    internal string Refuses(string given)
        => $"{Letter(given, given.AsSpan().IndexOfAnyExceptInRange('\0', '\x7F'))} of the text given, which is beyond ASCII, and {Untold}";

    /// <summary>Why none is told, as what follows a file's name; null where one is.</summary>
    public string? Untold { get; }

    /// <summary>What names it: a file read by one is read again where another is told.</summary>
    public string Key => Name ?? $"untold: {Untold}";

    /// <summary>The set <paramref name="name"/>.</summary>
    /// <param name="name">Its name, as .NET has it.</param>
    public static CharacterSet Of(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(name, null);
    }

    /// <summary>What says a file read before is in the set <paramref name="name"/> (<see cref="Codebase.CodeGraphFileEntry.Charset"/>); null of one read in none.</summary>
    /// <param name="name">The set its entry names.</param>
    internal static Func<CharacterSet?>? Asked(string? name) => name is null ? null : () => Of(name);

    /// <summary>No set, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as what follows a file's name.</param>
    public static CharacterSet None(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new(null, why);
    }

    /// <summary>
    /// <paramref name="bytes"/>, a file's whole content that is no text by its bytes alone for <paramref name="why"/>, read in the set, strictly: a byte the set gives no character leaves it unread. It is held whole,
    /// for how many bytes a character of a set took cannot be told of the character, which a text read from its file a block at a time is found by.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="why">Why they are no text by themselves (<see cref="EncodedTextReading.Why"/>).</param>
    internal EncodedTextReading Read(ReadOnlySpan<byte> bytes, string why)
    {
        if (Name is not { } name)
        {
            return EncodedTextReading.Unread(binary: false, $"{why}; {Untold}");
        }

        try
        {
            return EncodedTextReading.Of(new EncodedText(Strict(name).GetString(bytes), TextEncoding.Other) { Set = name, Found = bytes.ToArray() });
        }
        catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException or NotSupportedException)
        {
            return EncodedTextReading.Unread(binary: false, $"{why}; nor is it '{name}', the character set the tree's builds name");
        }
    }

    /// <summary>
    /// <paramref name="found"/>, a file read in the set, as its bytes are with <paramref name="text"/> in place of its text; or why it is not written. The lines the two begin and end with alike keep the bytes they were
    /// found as, for a set may have several codes of one character, and those between are encoded strictly. They are cut only where the set itself reads each side alone as it reads it in the file, which a line end within
    /// another state of its shifts is not; and what is made is read again before it is given, as every reader reads it, and is <paramref name="text"/>.
    /// </summary>
    /// <param name="found">The file as it was read.</param>
    /// <param name="text">The text it is to hold.</param>
    internal (byte[]? Bytes, string? Why) Write(EncodedText found, string text)
    {
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(text);

        var (name, bytes, was) = (Name!, found.Found!, found.Text);
        var set = Strict(name);
        var head = was.AsSpan().CommonPrefixLength(text);

        while (!BeginsLine(was, head) || !BeginsLine(text, head))
        {
            head--;
        }

        var tail = 0;

        while (tail < Math.Min(was.Length, text.Length) - head && was[^(tail + 1)] == text[^(tail + 1)])
        {
            tail++;
        }

        while (!BeginsLine(was, was.Length - tail) || !BeginsLine(text, text.Length - tail))
        {
            tail--;
        }

        if (Cut(set, bytes, was, head) is not { } from || Cut(set, bytes, was, was.Length - tail) is not { } to)
        {
            return (null, $"where its lines end cannot be told from its bytes in '{name}', the character set the tree's builds name, so those not changed would not be kept as they are");
        }

        byte[] made;

        try
        {
            made = [.. bytes.AsSpan(0, from), .. set.GetBytes(text[head..^tail]), .. bytes.AsSpan(to)];
        }
        catch (EncoderFallbackException ex)
        {
            return (null, $"{Letter(text, head + ex.Index)}, which '{name}', the character set the tree's builds name, does not hold");
        }

        if (EncodedText.Read(made, () => this) is { IsRead: true } again && string.Equals(again.Text.Text, text, StringComparison.Ordinal))
        {
            return (made, null);
        }

        return Reads(set, made, text) ? (null, $"with this change its bytes would read as {(BinaryContent.Holds(made) ? "no text" : "UTF-8")}, and not as '{name}', the character set the tree's builds name")
            : (null, $"{Letter(text, head)}, or after it a character, which '{name}', the character set the tree's builds name, does not give back as it is written");
    }

    /// <summary><paramref name="bytes"/>, a line of a file, in the set; null where none is told, or it is no text of the set.</summary>
    /// <param name="bytes">The line's bytes.</param>
    internal string? Line(byte[] bytes)
    {
        try
        {
            return Name is { } name ? Strict(name).GetString(bytes) : null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>The set <paramref name="name"/>, which gives a byte that is none of its characters, and a character it does not hold, as a failure.</summary>
    private static Encoding Strict(string name)
    {
        var twins = new SecondCodes(CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name));
        return CodePagesEncodingProvider.Instance.GetEncoding(name, EncoderFallback.ExceptionFallback, twins) ?? Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, twins);
    }

    /// <summary>
    /// What reads the bytes a strict set refuses: a second code of a character, which .NET refuses where it writes the character by its first, is that character (NEC's own of Shift_JIS); any other is a failure. What
    /// <paramref name="set"/>, not strict, gives for bytes that are none of its characters is one of three.
    /// </summary>
    private sealed class SecondCodes(Encoding set) : DecoderFallback
    {
        public override int MaxCharCount => 1;

        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer(set);

        private sealed class Buffer(Encoding set) : DecoderFallbackBuffer
        {
            private char _given;
            private bool _isLeft;

            public override int Remaining => _isLeft ? 1 : 0;

            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                if (set.GetString(bytesUnknown) is not [var given and not ('?' or '\u30FB' or '\uFFFD')] || bytesUnknown.Length < 2)
                {
                    throw new DecoderFallbackException("The bytes are no character of the set.", bytesUnknown, index);
                }

                (_given, _isLeft) = (given, true);
                return true;
            }

            public override char GetNextChar()
            {
                if (!_isLeft)
                {
                    return '\0';
                }

                _isLeft = false;
                return _given;
            }

            public override bool MovePrevious() => false;

            public override void Reset() => _isLeft = false;
        }
    }

    /// <summary>Whether a line of <paramref name="text"/> begins at <paramref name="at"/>, or the text ends there.</summary>
    private static bool BeginsLine(string text, int at)
        => at == 0 || at == text.Length || (LineEnds.Ends(text[at - 1]) && !LineEnds.Joined(text[at - 1], text[at]));

    /// <summary>The byte of <paramref name="bytes"/>, which <paramref name="set"/> reads as <paramref name="text"/>, that its character <paramref name="at"/>, where a line begins, begins at; null where the two sides of it do not each read alone as they do together.</summary>
    private static int? Cut(Encoding set, byte[] bytes, string text, int at)
    {
        if (at == 0 || at == text.Length)
        {
            return at == 0 ? 0 : bytes.Length;
        }

        var decoder = set.GetDecoder();
        var read = 0;

        for (var from = 0; from < bytes.Length && read < at;)
        {
            Work.Step();
            var ending = bytes.AsSpan(from).IndexOfAny((byte)'\r', (byte)'\n');
            var next = ending < 0 ? bytes.Length : from + ending + 1;
            read += decoder.GetChars(bytes.AsSpan(from, next - from), new char[set.GetMaxCharCount(next - from)], flush: false);
            from = next;

            if (read == at)
            {
                return Reads(set, bytes.AsSpan(0, from), text.AsSpan(0, at)) && Reads(set, bytes.AsSpan(from), text.AsSpan(at)) ? from : null;
            }
        }

        return null;
    }

    private static bool Reads(Encoding set, ReadOnlySpan<byte> bytes, ReadOnlySpan<char> text)
    {
        try
        {
            return set.GetString(bytes).AsSpan().SequenceEqual(text);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>The character of <paramref name="text"/> at <paramref name="at"/> and its line, as a refusal names them.</summary>
    private static string Letter(string text, int at)
        => $"line {LineEnds.Count(text.AsSpan(0, Math.Min(at + 1, text.Length)))} holds " + (Rune.TryGetRuneAt(text, at, out var letter) ? $"'{letter}' (U+{letter.Value:X4})" : "half a character");
}
