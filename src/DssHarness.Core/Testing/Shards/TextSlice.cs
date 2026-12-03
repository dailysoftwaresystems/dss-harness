namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A slice of a text as the key of an index: its characters, never copied, and a hash of them made in constant steps from
/// its text's (<see cref="TextSlices"/>). So an index keyed by the slice at each separator of a name - each part of a path
/// before a case, each end of a dotted id - holds and hashes characters linear in the name's length, never a copy of each
/// slice. Two are equal where their characters are: the hash first, then each character, so two slices whose hashes meet
/// are never taken for one.
/// </summary>
internal readonly struct TextSlice : IEquatable<TextSlice>
{
    private readonly ReadOnlyMemory<char> _text;

    private readonly ulong _hash;

    /// <summary>A slice and its hash, as <see cref="TextSlices"/> makes it.</summary>
    /// <param name="text">Its characters.</param>
    /// <param name="hash">Their hash.</param>
    internal TextSlice(ReadOnlyMemory<char> text, ulong hash)
    {
        _text = text;
        _hash = hash;
    }

    /// <summary>The whole of <paramref name="text"/>: a step for each of its characters.</summary>
    /// <param name="text">The text, asked of an index.</param>
    public static TextSlice Of(string text) => new TextSlices(text).Whole;

    /// <inheritdoc/>
    public bool Equals(TextSlice other) => _hash == other._hash && _text.Span.SequenceEqual(other._text.Span);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is TextSlice other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => unchecked((int)(_hash ^ (_hash >> 32)));

    /// <inheritdoc/>
    public override string ToString() => _text.ToString();

    /// <summary>Whether two slices hold the same characters.</summary>
    public static bool operator ==(TextSlice left, TextSlice right) => left.Equals(right);

    /// <summary>Whether two slices hold different characters.</summary>
    public static bool operator !=(TextSlice left, TextSlice right) => !left.Equals(right);
}

/// <summary>
/// The hash of every prefix of one text, made in a step for each of its characters (<see cref="Work.Step"/>), from which the
/// key of any slice of it is made in constant steps (<see cref="Slice"/>): a polynomial hash over 64 bits, a slice's the
/// difference of two prefixes'.
/// </summary>
internal sealed class TextSlices
{
    /// <summary>What each character's hash is multiplied by as the next is added: odd, so no power of it is ever zero.</summary>
    private const ulong Base = 1_000_003;

    private readonly string _text;

    private readonly ulong[] _prefix;

    private readonly ulong[] _power;

    /// <summary>The prefixes' hashes of <paramref name="text"/>.</summary>
    /// <param name="text">The text whose slices are keys.</param>
    public TextSlices(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        _text = text;
        _prefix = new ulong[text.Length + 1];
        _power = new ulong[text.Length + 1];
        _power[0] = 1;

        for (var at = 0; at < text.Length; at++)
        {
            Work.Step();

            _prefix[at + 1] = unchecked((_prefix[at] * Base) + text[at]);
            _power[at + 1] = unchecked(_power[at] * Base);
        }
    }

    /// <summary>The whole text, as a key.</summary>
    public TextSlice Whole => Slice(0, _text.Length);

    /// <summary>The characters from <paramref name="start"/> up to <paramref name="end"/>, as a key, in constant steps.</summary>
    /// <param name="start">Where the slice begins.</param>
    /// <param name="end">Where it ends, after its last character.</param>
    public TextSlice Slice(int start, int end)
        => new(_text.AsMemory(start, end - start), unchecked(_prefix[end] - (_prefix[start] * _power[end - start])));
}
