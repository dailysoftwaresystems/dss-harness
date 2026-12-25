using System.CommandLine.Parsing;

namespace DssHarness.Core.Processes;

/// <summary>
/// One command line written as text - a set-up's <c>up</c> or <c>down</c> and a line of an action file's <c>run</c>
/// block as they were written up to 0.7.2, until commands became lists of words, and a running process's command line
/// - split into a program and its arguments, with no shell between the harness and the program.
/// </summary>
/// <remarks>
/// The one owner of how such a line is read, so the list a retired line is refused naming (<see cref="Retired"/>) is
/// exactly the command it ran. No shell parses it: no word splitting beyond the one rule below, no globbing, no
/// variables, no <c>&amp;&amp;</c> or pipes - each of those reaches the program as its own argument.
/// </remarks>
public static class CommandLineText
{
    /// <summary>
    /// Whether <paramref name="line"/> can be split without losing arguments.
    /// </summary>
    /// <remarks>
    /// <c>CommandLineParser.SplitCommandLine</c> honours double quotes only and understands no
    /// escape, and an unterminated double quote makes it return everything <em>before</em> the
    /// quote and drop the rest of the line with no error at all. Measured, on System.CommandLine
    /// 2.0.12: <c>dotnet build "unterminated -c Release</c> splits to <c>[dotnet, build]</c>, and
    /// <c>tool --x "a b" "c</c> splits to <c>[tool, --x, a b]</c>. A line that lost its last three
    /// arguments still runs, still exits zero, and still looks like it did the work. So the line is
    /// refused where it is read instead.
    /// </remarks>
    /// <param name="line">One trimmed command line.</param>
    private static bool HasBalancedQuotes(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Count(character => character == '"') % 2 == 0;
    }

    /// <summary>
    /// The program and arguments <paramref name="line"/> names, or why it names none that can run: the end of a
    /// sentence beginning with the line, such as <c>has an unbalanced double quote. ...</c>.
    /// </summary>
    /// <remarks>
    /// Double quotes group words and are dropped; nothing else is special. Space around the line is not part of it. A
    /// line refused here is never run in part.
    /// </remarks>
    /// <param name="line">One command line.</param>
    /// <param name="arguments">The program first, then its arguments; empty where the line is refused.</param>
    /// <returns>Why the line is refused, or <see langword="null"/> where it names a program.</returns>
    public static string? Split(string line, out IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(line);

        arguments = [];

        if (!HasBalancedQuotes(line))
        {
            return "has an unbalanced double quote. The command splitter drops everything after an unterminated quote "
                + "without a word, so this line would run with its remaining arguments missing.";
        }

        var split = CommandLineParser.SplitCommandLine(line.Trim()).ToArray();

        if (split.Length == 0 || string.IsNullOrEmpty(split[0]))
        {
            return "names no program.";
        }

        arguments = split;

        return null;
    }

    /// <summary>
    /// Why a command written as text where a list of words is read is refused, as a whole sentence after
    /// <paramref name="subject"/>: what the text was read as until it was refused - its words split as
    /// <see cref="Split"/> splits them, a line of an action file's <c>run</c> block each a command of its own
    /// (<see cref="Lines"/>) - written out as the list to put in its place (<see cref="CommandList"/>), so the commands
    /// the list runs are exactly those the text ran. Text no split reads - a quote left open, a line naming no program,
    /// a block of blank and comment lines alone - is told the list's general form.
    /// </summary>
    /// <param name="subject">What wrote the text, as a refusal names it: <c>a step's 'run'</c>.</param>
    /// <param name="written">The text, as the file holds it.</param>
    /// <param name="lines">
    /// Whether the text is a block of lines, each a command run in turn - an action file's <c>run</c> - rather than one
    /// command.
    /// </param>
    /// <remarks>
    /// The one refusal of the form read until commands became lists, an action file's and a set-up's alike - a set-up's by
    /// the scan of the file before it is read (<see cref="Configuration.MisplacedKeys"/>) and by the reader of the value
    /// (<see cref="Configuration.SetUpLineConverter"/>), so nothing that skips the scan loads one: the text is never run,
    /// in part or whole, and the refusal shows what to write. A block is not quoted back, for its lines would break the
    /// refusal's own; the place of the key says where it is.
    /// </remarks>
    public static string Retired(string subject, string written, bool lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentNullException.ThrowIfNull(written);

        const string Command = "a command is a list of words, its program and then its arguments, handed to it with no shell between";

        if (!lines)
        {
            var list = Split(written, out var words) is null
                ? $"write it as {CommandList.Said(words)}, the words it was read as"
                : "write it as [\"<program>\", \"<argument>\", ...], one string for each word";

            return $"{subject} is one string, '{written}', which is no longer read: {Command} - {list}; a list of such lists "
                + "runs each in turn.";
        }

        var sequence = ReadAs(Lines(written)) is { } read
            ? $"write it as {read}, the commands its lines were read as"
            : $"write it as {Placeholder}, one list of words for each command";

        return $"{subject} is text, which is no longer read: {Command}, and {subject} is a list of such lists, run in "
            + $"turn - {sequence}.";
    }

    /// <summary>The characters a shell gives a meaning, quotes included: text holding any is no plain line (<see cref="Plain"/>).</summary>
    public const string ShellCharacters = "|&;$<>`()\\*?'\"";

    /// <summary>
    /// The words of an action step's <c>run</c> written as one plain line - deprecated, read until the list form replaces
    /// it: one command, its blank and comment lines aside (<see cref="Lines"/>), holding no quote and no character a shell
    /// gives a meaning (<see cref="ShellCharacters"/>), split by white space alone with no shell between; or none where
    /// the text is anything else, which is refused (<see cref="Retired"/>).
    /// </summary>
    /// <param name="text">The text, as the file holds it.</param>
    public static IReadOnlyList<string>? Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Lines(text) is [var line] && line.IndexOfAny(ShellCharacters.ToCharArray()) < 0
            ? line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            : null;
    }

    /// <summary>The general form of a list of commands, each a list of words, told where no text shows the list to write.</summary>
    public const string Placeholder = "[[\"<program>\", \"<argument>\", ...], ...]";

    /// <summary>
    /// The commands <paramref name="lines"/> - each a command written as text - were read as, said as the list of them to
    /// write in their place (<see cref="CommandList.Sequence"/>); or none where a line is read as no command
    /// (<see cref="Split"/>), or there is no line.
    /// </summary>
    /// <param name="lines">The commands, each as text.</param>
    public static string? ReadAs(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var commands = new List<IReadOnlyList<string>>();

        foreach (var line in lines)
        {
            if (Split(line, out var words) is not null)
            {
                return null;
            }

            commands.Add(words);
        }

        return commands.Count > 0 ? CommandList.Sequence(commands) : null;
    }

    /// <summary>
    /// The lines of a block of command lines - an action file's <c>run</c> block as it was written until it became a
    /// list - that name commands: each trimmed, blank lines and lines whose first character is <c>#</c> left out.
    /// </summary>
    /// <param name="block">The block's text.</param>
    internal static IReadOnlyList<string> Lines(string block)
    {
        ArgumentNullException.ThrowIfNull(block);

        return [.. block.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#')];
    }
}
