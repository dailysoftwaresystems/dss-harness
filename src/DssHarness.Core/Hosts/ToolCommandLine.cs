namespace DssHarness.Core.Hosts;

/// <summary>
/// The one way this tool writes an option given a value into a command line another of its own processes reads - a host's
/// agent running a leg for the machine that asks, harness_read's child running a verb for an agent
/// (<see cref="Agents.Runtime.HarnessReadVerbs.Line"/>) - and reads one back: the option and its value as one word,
/// <c>--option=value</c>, which the tool's parser reads as the option given that value whatever the value begins with, so a
/// value that begins with <c>-</c> is that value and never an option of its own; an empty value as two words, the option
/// then an empty word, since the parser refuses <c>--option=</c> and reads an empty word as a value and never an option.
/// No word is a file of words to read: the tool's parser reads none, on any command.
/// </summary>
/// <remarks>
/// A value carried as bytes (<see cref="HostArgument.Carrying"/>) stays the word after its option: it crosses as its base64
/// text, which never begins with <c>-</c>, and is never made whole as text on the machine that carries it.
/// </remarks>
public static class ToolCommandLine
{
    /// <summary>The words that give <paramref name="option"/> <paramref name="value"/>: one, or the option and an empty word where the value is empty.</summary>
    /// <param name="option">The option, as the command spells it.</param>
    /// <param name="value">Its value, as given.</param>
    public static IReadOnlyList<string> Valued(string option, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(option);
        ArgumentNullException.ThrowIfNull(value);

        return value.Length == 0 ? [option, string.Empty] : [$"{option}={value}"];
    }

    /// <summary>
    /// The value <paramref name="arguments"/> first give <paramref name="option"/>, in either form a command line holds it:
    /// <c>--option=value</c>, as <see cref="Valued"/> writes it, and <c>--option value</c>, as a request an earlier build wrote
    /// spells it; null where they give it none. One look at each word.
    /// </summary>
    /// <param name="arguments">The command's arguments, as text.</param>
    /// <param name="option">The option, as the command spells it.</param>
    public static string? ValueOf(IReadOnlyList<string> arguments, string option)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrWhiteSpace(option);

        for (var at = 0; at < arguments.Count; at++)
        {
            var word = arguments[at];

            if (word.Length > option.Length && word[option.Length] == '=' && word.StartsWith(option, StringComparison.Ordinal))
            {
                return word[(option.Length + 1)..];
            }

            if (string.Equals(word, option, StringComparison.Ordinal))
            {
                return at + 1 < arguments.Count ? arguments[at + 1] : null;
            }
        }

        return null;
    }
}
