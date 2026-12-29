using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Results;

/// <summary>
/// A shell's own word of a program a signal ended: bash's <c>run.sh: line 21:  1630 Bus error: 10    ./tests --all</c>, with
/// what follows a program's name of a core it left, and the bare words - <c>Segmentation fault (core dumped)</c> - a shell
/// prints that names no command. It is an error where the program that printed the log ended by that very signal, which its
/// exit code says as 128 and the signal's number, for then nothing else can have said it: the last such line is why. Where the
/// code does not say so - a script went on past it, or a test printed such words - bash's line is told as it was said, a note,
/// never as why the log's program failed; and the bare words, which any program may print, are left to the others.
/// </summary>
internal sealed class ShellSignalParser : IBuiltInParser
{
    /// <summary>The tool what it reads is said by.</summary>
    internal const string Tool = "shell";

    /// <summary>The words each signal is said by, with its name and the number it has, on Linux and on macOS where they differ.</summary>
    private static readonly (string Words, string Signal, int[] Numbers)[] Signals =
    [
        ("Hangup", "SIGHUP", [1]),
        ("Quit", "SIGQUIT", [3]),
        ("Illegal instruction", "SIGILL", [4]),
        ("Trace/breakpoint trap", "SIGTRAP", [5]),
        ("Trace/BPT trap", "SIGTRAP", [5]),
        ("Aborted", "SIGABRT", [6]),
        ("Abort trap", "SIGABRT", [6]),
        ("Bus error", "SIGBUS", [7, 10]),
        ("Floating point exception", "SIGFPE", [8]),
        ("Killed", "SIGKILL", [9]),
        ("Segmentation fault", "SIGSEGV", [11]),
        ("Terminated", "SIGTERM", [15]),
    ];

    private static readonly string Words = string.Join('|', Signals.Select(signal => Regex.Escape(signal.Words)));

    private static readonly Regex OfAShell = LinearRegex.Compile($@"^.+: line \d+:\s+\d+ (?<words>{Words})(?:: \d+)?(?: +\(core dumped\))?(?:\s+(?<command>\S.*))?$");

    private static readonly Regex Bare = LinearRegex.Compile($@"^(?<words>{Words})(?:: \d+)?(?: +\(core dumped\))?$");

    /// <summary>How many of a command's first words name it.</summary>
    private const int Named = 8;

    public string Name => "shell-signal";

    public IResultReading Begin() => new Reading();

    private sealed class Reading : IResultReading
    {
        private readonly List<(string Words, string? Command, bool Shell, (int From, int To) Log)> _said = [];

        public LineTaken Offer(NumberedLine line, ResultSink sink)
        {
            var shell = OfAShell.Match(line.Text);
            var said = shell.Success ? shell : Bare.Match(line.Text);

            if (said.Success)
            {
                _said.Add((said.Groups["words"].Value, ParsedText.Text(said.Groups["command"]), shell.Success, (line.Number, line.Last)));
            }

            return shell.Success ? LineTaken.Took : LineTaken.Left;
        }

        public LineTaken End(ResultSink sink)
        {
            var why = sink.Exit is { } exit ? _said.FindLastIndex(said => Of(said.Words).Numbers.Contains(exit - 128)) : -1;

            foreach (var (at, said) in _said.Index())
            {
                var of = Of(said.Words);
                var command = said.Command is { } words ? $": {First(words)}" : string.Empty;

                if (at == why)
                {
                    sink.Add(new Diagnostic(Tool, "error", null, $"a program was ended by {of.Signal} ({said.Words}), exit code {sink.Exit!.Value.ToString(CultureInfo.InvariantCulture)}{command}", Log: said.Log));
                }
                else if (said.Shell)
                {
                    sink.Add(new Diagnostic(Tool, "note", null, $"a shell said '{said.Words}'{command}", Log: said.Log));
                }
            }

            _said.Clear();

            return LineTaken.Took;
        }

        private static (string Words, string Signal, int[] Numbers) Of(string words) => Signals.First(signal => signal.Words == words);

        /// <summary>The words a command begins with, enough to tell it by; its line in the log holds it whole.</summary>
        private static string First(string command)
        {
            var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            return words.Length <= Named ? string.Join(' ', words) : $"{string.Join(' ', words[..Named])} \u2026";
        }
    }
}
