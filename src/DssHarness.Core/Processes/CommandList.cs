using System.Text.Json;
using DssHarness.Core.Configuration;

namespace DssHarness.Core.Processes;

/// <summary>
/// How a command - a program and its arguments, a list of words handed to it with no shell between - is written back where
/// a person reads it: a list of strings, each word as JSON writes a string, so a word holding a space, a quote or nothing at
/// all reads as the one word it is. JSON's form of a list is YAML's flow form too, so a refusal shows a command as either
/// file writes it. The one owner of that form.
/// </summary>
public static class CommandList
{
    /// <summary>The command <paramref name="words"/>, as a list of strings: <c>["cmake", "--build", "my dir"]</c>.</summary>
    /// <param name="words">Its program, then its arguments.</param>
    public static string Said(IEnumerable<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        return $"[{string.Join(", ", words.Select(word => JsonSerializer.Serialize(word, JsonConfigOptions.OnOneLine)))}]";
    }

    /// <summary>
    /// The commands <paramref name="commands"/>, in the order they run, as a list of such lists:
    /// <c>[["cmake", "--build", "build"], ["ctest"]]</c>.
    /// </summary>
    /// <param name="commands">Each command's words.</param>
    public static string Sequence(IEnumerable<IEnumerable<string>> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        return $"[{string.Join(", ", commands.Select(Said))}]";
    }
}
