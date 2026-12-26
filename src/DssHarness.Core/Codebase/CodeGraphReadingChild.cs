using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What reads the files of a language in a process of its own, for a library no process of the tool is to load: found, made with no argument, by the one scan of the core
/// (<see cref="CoreImplementations{T}"/>), as every part of a language is, so nothing outside the language's own folder names it.
/// </summary>
public interface ICodeGraphReadingChild
{
    /// <summary>The language, by the name its resolver goes by (<see cref="ICodeGraphResolver.Language"/>).</summary>
    string Language { get; }

    /// <summary>Reads what <paramref name="input"/> asks for and answers on <paramref name="output"/>; what the process exits with.</summary>
    /// <param name="arguments">What the language's own reader gave the child, in its order.</param>
    /// <param name="input">What is asked.</param>
    /// <param name="output">Where the answers go.</param>
    /// <param name="error">Where it says why it read nothing.</param>
    int Run(IReadOnlyList<string> arguments, TextReader input, Stream output, TextWriter error);
}

/// <summary>The hidden command a language's reading child (<see cref="ICodeGraphReadingChild"/>) is started by, one for every language that has one.</summary>
public static class CodeGraphReadingChildren
{
    /// <summary>The command's name.</summary>
    public const string CommandName = "graph-read";

    /// <summary>The words that start the child of <paramref name="language"/>, given <paramref name="arguments"/>.</summary>
    internal static IReadOnlyList<string> Words(string language, params IReadOnlyList<string> arguments) => [CommandName, language, .. arguments];

    /// <summary>Runs the child of <paramref name="language"/>; a usage error where this build has none.</summary>
    /// <param name="language">The language.</param>
    /// <param name="arguments">What the child is given.</param>
    /// <param name="input">What it is asked.</param>
    /// <param name="output">Where it answers.</param>
    /// <param name="error">Where it says why it read nothing.</param>
    public static int Run(string language, IReadOnlyList<string> arguments, TextReader input, Stream output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(error);

        if (CoreImplementations<ICodeGraphReadingChild>.OfThisBuild.FirstOrDefault(child => child.Language == language) is { } child)
        {
            return child.Run(arguments, input, output, error);
        }

        error.WriteLine($"no language '{language}' is read in a process of its own");
        return (int)HarnessExit.UsageError;
    }
}
