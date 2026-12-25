namespace DssHarness.Core.Output;

/// <summary>
/// Words a problem holds, made only when the problem is said: what names a step by its dotted path - as long as the step
/// is deep - is made where a refusal is written, never where a check that holds would drop it. The one shape every
/// check hands such words in, and every owner of a rule takes them in - asked once, never first with stand-in words to
/// learn whether it holds; made the first time they are said, and the same words after.
/// </summary>
public sealed class Said
{
    private readonly Func<string> _words;
    private string? _made;

    /// <summary>Words made by <paramref name="words"/> when they are first said.</summary>
    /// <param name="words">Makes the words.</param>
    public Said(Func<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        _words = words;
    }

    /// <summary>Words already made, said as they are: what names a thing by no path.</summary>
    /// <param name="words">The words.</param>
    public static Said Of(string words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return new Said(() => words) { _made = words };
    }

    /// <summary>The words, made the first time they are said.</summary>
    public override string ToString() => _made ??= _words();
}
