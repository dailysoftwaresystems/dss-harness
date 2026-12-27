using System.Buffers;
using System.Text;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Processes;

/// <summary>
/// A batch file as Windows starts one: through cmd.exe, which reads the line it is handed as its own. The one owner of that
/// line: a batch file is started by the system's own cmd.exe (<see cref="Cmd"/>) given a line written here
/// (<see cref="Line"/>), its path and each argument holding a space or what cmd reads as its own quoted, so the file is
/// handed each argument as it was passed - a <c>(</c> in its path or an argument among them; and what no line carries
/// exactly (<see cref="Unsaid"/>) - a <c>%</c>, which cmd expands inside quotes too, a quote, a control character - is
/// refused: by the process runner before any start, naming the argument (<see cref="IProcessRunner.RunAsync"/>), or the
/// file whose path holds one as a program that could not be started. Every start on Windows writes its line here (<see cref="CommandLine"/>): the process runner's own, the step
/// that places a child, the container that isolates one, a detached start. And the one table of what cmd reads as its own
/// outside quotes (<see cref="Reread"/>), for a program that hands what it is given to cmd.exe unquoted, as fvm does.
/// </summary>
public static class BatchFiles
{
    /// <summary>
    /// What cmd.exe reads as its own in a line it is handed, outside quotes: its separators and redirections, a block's
    /// parentheses, its escape, a variable's <c>%</c> and a delayed one's <c>!</c>, a quote that turns its quoting, and a
    /// line's end.
    /// </summary>
    private static readonly char[] CmdOwn = ['&', '|', '<', '>', '(', ')', '^', '%', '!', '"', '\r', '\n'];

    /// <summary>
    /// What parts a batch file's arguments, outside quotes: a space, a <c>,</c>, a <c>;</c>, an <c>=</c> - a tab, as every
    /// control character, no line carries (<see cref="Unsaid"/>).
    /// </summary>
    private const string Separators = " ,;=";

    /// <summary>
    /// What a batch file's path or argument is quoted for: what cmd reads as its own outside quotes (<see cref="CmdOwn"/>),
    /// which it reads literally inside them, and what parts a batch file's arguments (<see cref="Separators"/>). Of cmd's own,
    /// what no line carries is refused before any is quoted (<see cref="Unsaid"/>).
    /// </summary>
    private static readonly SearchValues<char> Quoted = SearchValues.Create([.. CmdOwn, .. Separators]);

    /// <summary>
    /// What no line carries to a batch file as it is, beside every control character, each with what help says of it: a
    /// <c>%</c>, which cmd.exe expands inside quotes too, and a quote, which turns cmd's quoting. The one set
    /// <see cref="Unsaid"/> refuses and <see cref="UnsaidSaid"/> says.
    /// </summary>
    private static readonly (char Character, string Why)[] Unsayable = [('%', ", which cmd.exe expands inside quotes too"), ('"', string.Empty)];

    /// <summary>The characters of <see cref="Unsayable"/>, as <see cref="Unsaid"/> looks for them.</summary>
    private static readonly SearchValues<char> UnsayableCharacters = SearchValues.Create([.. Unsayable.Select(each => each.Character)]);

    /// <summary>The characters cmd.exe reads as its own, as help says them: each that prints, then a line's end.</summary>
    public static string Said { get; } = string.Join(' ', CmdOwn.Where(character => !char.IsControl(character))) + ", a line's end";

    /// <summary>What no line carries to a batch file as it is, as help says it: each of <see cref="Unsayable"/>, then a control character.</summary>
    public static string UnsaidSaid { get; } = string.Join(", ", Unsayable.Select(each => $"a '{each.Character}'{each.Why}")) + " or a control character";

    /// <summary>The system's own cmd.exe, by its whole path: never one a PATH or <c>ComSpec</c> names.</summary>
    public static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>
    /// Whether <paramref name="program"/> names a batch file: <c>.bat</c> or <c>.cmd</c> in any case, the dots and spaces
    /// Windows drops from a name's end dropped first.
    /// </summary>
    /// <param name="program">The program as it is named to start.</param>
    public static bool Is(string program)
    {
        ArgumentNullException.ThrowIfNull(program);

        var extension = Path.GetExtension(PlatformPaths.WindowsEndless(program));

        return extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The first of <paramref name="arguments"/> cmd.exe would read again as its own, handed to it unquoted - by fvm, say;
    /// <see langword="null"/> where none would be.
    /// </summary>
    /// <param name="arguments">What a program hands cmd.exe as it is.</param>
    public static string? Reread(IEnumerable<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        return arguments.FirstOrDefault(argument => argument.IndexOfAny(CmdOwn) >= 0);
    }

    /// <summary>The first of <paramref name="texts"/> no line carries to a batch file as it is; <see langword="null"/> where each is carried.</summary>
    /// <param name="texts">A batch file's path, or its arguments.</param>
    public static string? Unsaid(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);

        return texts.FirstOrDefault(text => text.AsSpan().IndexOfAny(UnsayableCharacters) >= 0 || text.Any(char.IsControl));
    }

    /// <summary>
    /// What the system's cmd.exe (<see cref="Cmd"/>) is given after its own path to start the batch file at
    /// <paramref name="path"/> with <paramref name="arguments"/>, each arriving as it is: <c>/d</c>, no AutoRun of the
    /// machine's or the user's; <c>/v:off</c>, so a <c>!</c> is read as written; <c>/s /c</c>, the rest run with only its
    /// outer quotes taken off; then the file's path quoted, and each argument that is empty or holds a space or what cmd
    /// reads as its own quoted, where cmd reads it literally and the batch file reads it as one argument.
    /// </summary>
    /// <param name="path">The batch file, by its whole path.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <exception cref="ArgumentException">
    /// The path or an argument holds what no line carries as it is (<see cref="Unsaid"/>): a caller's defect, for the
    /// process runner refuses such a start before any line is written (<see cref="IProcessRunner.RunAsync"/>).
    /// </exception>
    public static string Line(string path, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(arguments);

        if (Unsaid([path, .. arguments]) is { } unsaid)
        {
            throw new ArgumentException($"'{unsaid}' holds {UnsaidSaid}, which no line cmd.exe is handed carries to a batch file as it is.", nameof(arguments));
        }

        var line = new StringBuilder("/d /s /v:off /c \"\"").Append(path).Append('"');

        foreach (var argument in arguments)
        {
            line.Append(' ');

            if (argument.Length == 0 || argument.AsSpan().ContainsAny(Quoted))
            {
                line.Append('"').Append(argument).Append('"');
            }
            else
            {
                line.Append(argument);
            }
        }

        return line.Append('"').ToString();
    }

    /// <summary>
    /// The whole command line Windows is handed to start <paramref name="program"/> with <paramref name="arguments"/>: a batch
    /// file's the system's cmd.exe and its <see cref="Line"/>, any other program's its path quoted - a path holds no quote -
    /// and its arguments as the C runtime reads a command line back into words.
    /// </summary>
    /// <param name="program">The program, by its whole path.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <exception cref="ArgumentException">A batch file's path or argument holds what no line carries as it is.</exception>
    public static string CommandLine(string program, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);
        ArgumentNullException.ThrowIfNull(arguments);

        return Is(program) ? $"\"{Cmd}\" {Line(program, arguments)}"
            : arguments.Count == 0 ? $"\"{program}\""
            : $"\"{program}\" {DetachedProcessLauncher.CommandLine(arguments)}";
    }
}
