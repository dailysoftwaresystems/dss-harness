namespace DssHarness.Core.Git;

/// <summary>
/// git's output read as lines, the one rule for every reader of it. git ends each line with a line feed alone on every
/// system: Git for Windows too, which sets its standard input, output and error to binary mode before any command runs
/// (compat/mingw.c, <c>wmain</c>: <c>_setmode(_fileno(stdout), _O_BINARY)</c>), so no line feed it writes becomes a
/// carriage return and a line feed. A line is cut at each line feed and nowhere else, and a carriage return is the line's
/// own wherever it is - a name git prints may end with one - never dropped. Every other child's output is cut by
/// <see cref="Processes.LineSplitter"/>, as it arrives or all of it at once (<see cref="Processes.LineSplitter.LinesOf"/>),
/// which reads a carriage return before a line feed as the line's ending.
/// </summary>
internal static class GitLines
{
    /// <summary>
    /// Every line of <paramref name="output"/>, in order, each as git printed it: empty ones kept, so a line can be read by
    /// its position, and a last line with no line feed after it still a line.
    /// </summary>
    /// <param name="output">What git wrote, all of it.</param>
    public static IReadOnlyList<string> Of(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (output.Length == 0)
        {
            return [];
        }

        var lines = output.Split('\n');

        return output[^1] == '\n' ? lines[..^1] : lines;
    }
}
