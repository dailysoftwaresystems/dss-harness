namespace DssHarness.Core.FileSystem;

/// <summary>
/// A path, or a name, keyed as a check that refuses compares it (<see cref="PathCase.Refusing"/>): made only by keying
/// text (<see cref="UnicodeFolding.Key"/>), or as what of a key follows its own names (<see cref="After"/>), so a path left
/// unkeyed can never reach a comparison of keys - which would let another spelling of a refused place through. Two are
/// alike where their texts are, exactly.
/// </summary>
internal sealed record RefusingKey
{
    private RefusingKey(string text) => Text = text;

    /// <summary>The key's text: each separator where it stood, and none made.</summary>
    public string Text { get; }

    /// <summary>The key of <paramref name="text"/> (<see cref="UnicodeFolding.Key"/>), a path whole or a name.</summary>
    /// <param name="text">A path, whole, or a name.</param>
    internal static RefusingKey Of(string text) => new(UnicodeFolding.Key(text));

    /// <summary>
    /// What of this key follows its first <paramref name="length"/> characters, a separator standing right after them: the
    /// key of what of the path follows the same names, as a key keeps each separator where it stands and makes none.
    /// </summary>
    /// <param name="length">How many characters of it name what is taken off, a separator after them.</param>
    /// <exception cref="ArgumentOutOfRangeException">No separator of this key stands right after them.</exception>
    internal RefusingKey After(int length)
        => length >= 0 && length < Text.Length && PathContainment.IsSeparator(Text[length])
            ? new(Text[length..])
            : throw new ArgumentOutOfRangeException(nameof(length), length, "a key is taken after its own names alone, where a separator of it follows them");

    /// <inheritdoc/>
    public override string ToString() => Text;
}
