using System.Text;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What a path with a <c>*</c> becomes where a text stands for it: a place of a project's <c>paths</c>
/// (<see cref="PathMappings"/>) and a target of a package's <c>exports</c> (<see cref="PackageExports"/>) alike.
/// </summary>
internal static class StarredText
{
    /// <summary>The characters after a <c>$</c> that JavaScript's <c>replace</c> reads in the text it puts in another's place, where what it looks for has no group.</summary>
    private const string Special = "$&`'";

    /// <summary>
    /// <paramref name="text"/> with its first <c>*</c>, or each where <paramref name="every"/>, become
    /// <paramref name="put"/>. Where <paramref name="sequences"/>, as JavaScript's <c>replace</c> puts a text there: of it,
    /// <c>$$</c> a <c>$</c>, <c>$&amp;</c> the <c>*</c> itself, <c>$`</c> what stands before that <c>*</c> in
    /// <paramref name="text"/> and <c>$'</c> what stands after it, and every other <c>$</c> itself; else as it stands.
    /// <see langword="null"/> where it would be longer than any path (<see cref="CodeGraphIds.LongestPath"/>), which is told
    /// before more than that is put together. In steps of what it makes, whatever the two are.
    /// </summary>
    /// <param name="text">The path, as it is written.</param>
    /// <param name="put">What its <c>*</c> stands for.</param>
    /// <param name="every">Whether each <c>*</c> becomes it, and not the first alone.</param>
    /// <param name="sequences">Whether a <c>$</c> sequence in <paramref name="put"/> is read.</param>
    public static string? Put(string text, string put, bool every, bool sequences)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(put);

        var made = new StringBuilder();
        var from = 0;

        for (var star = text.IndexOf('*', StringComparison.Ordinal); star >= 0; star = every ? text.IndexOf('*', from) : -1)
        {
            made.Append(text, from, star - from);
            from = star + 1;

            for (var at = 0; at < put.Length; at++)
            {
                Work.Step();

                var special = sequences && put[at] == '$' && at + 1 < put.Length ? Special.IndexOf(put[at + 1], StringComparison.Ordinal) : -1;
                ReadOnlySpan<char> added = special switch
                {
                    0 => "$",
                    1 => "*",
                    2 => text.AsSpan(0, star),
                    3 => text.AsSpan(from),
                    _ => put.AsSpan(at, 1),
                };

                if ((long)made.Length + added.Length > CodeGraphIds.LongestPath)
                {
                    return null;
                }

                made.Append(added);
                at += special >= 0 ? 1 : 0;
            }
        }

        return (long)made.Length + text.Length - from > CodeGraphIds.LongestPath ? null : made.Append(text, from, text.Length - from).ToString();
    }
}
