using System.Buffers;

namespace DssHarness.Core.Processes;

/// <summary>
/// Words every shell reads as they are written - a POSIX shell's and cmd's alike, the shells a package manager hands its
/// scripts to - so text of them alone, joined with spaces, is read back as those words by whichever shell is handed it:
/// the one owner of what such a word is
/// (<see cref="Is"/>), of the words such text is (<see cref="Of"/>) and of the assignments they begin with
/// (<see cref="Assignments"/>). A package script's text is read so, and as
/// nothing else (<see cref="Testing.Shards.RunnerStart"/>, <see cref="Execution.HeavyCommands"/>).
/// </summary>
internal static class PlainWords
{
    /// <summary>
    /// The characters every shell reads as they are written: letters, digits and <c>_@+=:,./-</c>, none one a shell expands,
    /// splits, quotes or reads as an operator - but an <c>=</c> that begins a word with more after it, which zsh reads as
    /// the path of the command the rest names (EQUALS). The one set of them.
    /// </summary>
    internal static readonly SearchValues<char> Characters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_@+=:,./-");

    /// <summary>
    /// Whether <paramref name="word"/> is one every shell reads as it is written: not empty, every character of it one of
    /// <see cref="Characters"/>, and no <c>=</c> beginning it with more after it, which zsh reads as the path of the command
    /// the rest names (zshexpn(1), "= expansion").
    /// </summary>
    /// <param name="word">The word.</param>
    internal static bool Is(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        return word.Length > 0 && !(word.Length > 1 && word[0] == '=') && word.AsSpan().IndexOfAnyExcept(Characters) < 0;
    }

    /// <summary>
    /// The words <paramref name="text"/> is, parted at spaces, where every one is plain (<see cref="Is"/>) - so every shell
    /// reads the text as those words; null where one is not, or there is none.
    /// </summary>
    /// <param name="text">The text, as a shell would be handed it.</param>
    internal static IReadOnlyList<string>? Of(string text) => Parted(text) is { Count: > 0 } words ? words : null;

    /// <summary>The words <paramref name="text"/> is (<see cref="Of"/>), none where it holds none - where words may be handed it after its own; null where one is not plain.</summary>
    /// <param name="text">The text, as a shell would be handed it.</param>
    internal static IReadOnlyList<string>? Parted(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return words.All(Is) ? words : null;
    }

    /// <summary>
    /// The assignments <paramref name="words"/> - plain words (<see cref="Of"/>) - begin with, each its name and its value:
    /// a word that is a variable's name - letters, digits and <c>_</c>, no digit first - then an <c>=</c>, which a POSIX
    /// shell reads as a variable given the command after them (<c>NODE_ENV=test jest</c>), never as its program. Their
    /// count is where the command's program stands; none of them, the first word.
    /// </summary>
    /// <param name="words">The words, as <see cref="Of"/> gives them.</param>
    internal static IReadOnlyList<(string Name, string Value)> Assignments(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        var assigned = new List<(string Name, string Value)>();

        foreach (var word in words)
        {
            var equals = word.IndexOf('=', StringComparison.Ordinal);

            if (equals <= 0 || char.IsAsciiDigit(word[0]) || word.AsSpan(0, equals).IndexOfAnyExcept(NameCharacters) >= 0)
            {
                break;
            }

            assigned.Add((word[..equals], word[(equals + 1)..]));
        }

        return assigned;
    }

    /// <summary>The characters a POSIX shell spells a variable's name with: letters, digits and <c>_</c>.</summary>
    private static readonly SearchValues<char> NameCharacters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");
}
