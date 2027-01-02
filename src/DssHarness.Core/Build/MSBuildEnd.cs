using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>How a build MSBuild ran ended, where it did not pass, read from its exit code and from what it said.</summary>
/// <param name="Cut">
/// Whether it, or a process that built a part of it, can have been ended as it wrote, so a file it left can be half written.
/// </param>
/// <param name="Killed">Whether it had begun and something outside ended it, as its exit code or its want of any reason says.</param>
internal sealed record MSBuildEnd(bool Cut, bool Killed)
{
    /// <summary>
    /// The last line MSBuild says of every build it ends itself, at every verbosity and in every language, which ends with
    /// the time it took: <c>00:00:01.32</c>. It alone is not indented, as what a project's own command says is. Measured with
    /// the .NET SDKs 10.0.116 and 11.0.101. The terminal logger, which a build uses only where its configuration asks for it
    /// (<see cref="DotnetAdapter.TerminalLogger"/>), ends with <c>1.3s</c> in most languages; where it does not, as in
    /// Japanese, Korean, Russian and Chinese, each build that failed is taken for one that was cut, which costs a clean one.
    /// </summary>
    private static readonly Regex Took = LinearRegex.Compile(@"^\S.*(\d\d:\d\d:\d\d([.,]\d+)?|\d[.,]\d+s)\s*$");

    /// <summary>
    /// An error as MSBuild says one, whatever its language: after the word it never translates its code, where it has one, which a project or a task may spell as it will - <c>error my-gate:</c> - and before that word,
    /// of what it is where the task says so - <c>a.txt(3,4): shop gate error GATE1: ...</c>. Measured with the .NET SDK 11.0.101. What follows is no part of it: one of a project file itself names no
    /// project after it, and one of a solution names that. Where it stands in a file any word is its code; where only a name stands before it, or nothing, a code that is a plain word is none, for a sentence holds the
    /// word too: <c>log : error handling: ...</c>.
    /// </summary>
    private static readonly Regex Error = LinearRegex.Compile(
        $@"\(\d+(?:[,-]\d+)*\) ?: (?:[^:]*\s)?error (?:[^\s:]+ ?)?:|(?:^\s*|: )error {CodeUnplaced} ?:|: error :|: [^:]*\serror {CodeUnplaced} ?:");

    /// <summary>A code of an error that stands at no place of a file: no plain word.</summary>
    internal const string CodeUnplaced = @"[^\s:]*[\d_-][^\s:]*";

    /// <summary>Whether <paramref name="line"/> says an error as MSBuild says one.</summary>
    /// <param name="line">A line, with no colors.</param>
    internal static bool SaysError(string line) => Error.IsMatch(line);

    /// <summary>That a node of MSBuild's, which built a part of it, was gone before its time.</summary>
    private const string NodeGone = "error MSB4166:";

    /// <summary>That a tool it ran exited with a code, which the line ends with: a compiler, or a command a project runs.</summary>
    private static readonly string[] ToolExited = ["error MSB6006:", "error MSB3073:", "error MSB8066:"];

    /// <summary>The last whole number of a text, with its sign.</summary>
    private static readonly Regex LastNumber = LinearRegex.Compile(@"(-?\d+)\D*$");

    /// <summary>Reads how <paramref name="phase"/> ended.</summary>
    /// <param name="phase">The phase, which did not pass, and which no bound of the harness's stopped.</param>
    /// <param name="making">Whether a project of it had said what it makes (<see cref="MSBuildWitness.Making"/>).</param>
    /// <remarks>
    /// One whose last line is not MSBuild's was cut, as far as anything says: where dotnet refused to begin, a clean build is
    /// the price. It was killed where its exit code says so, or it exited 1, as Windows' taskkill has one exit, and said
    /// neither that nor any error - but only once MSBuild had begun: dotnet refuses in words of its own, in the user's
    /// language and with codes a killed child has too, where no SDK is the one asked for, an option lacks its value or its
    /// home cannot be written. It begins with a line of its own at the margin, and MSBuild's first, of the restore, is
    /// indented - but the terminal logger's, so with that one a build killed before a project said what it makes is failed;
    /// one killed before it said anything says nothing else. Its log is read a line at a time, once.
    /// </remarks>
    public static MSBuildEnd Of(PhaseResult phase, bool making)
    {
        ArgumentNullException.ThrowIfNull(phase);

        var cut = ChildEnd.Cut(phase.ExitCode);
        var said = false;
        var last = string.Empty;
        string? first = null;

        try
        {
            foreach (var line in phase.Output.Lines().Select(TerminalText.Plain))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    first ??= line;
                    last = line;
                }

                said |= Error.IsMatch(line);
                cut |= line.Contains(NodeGone, StringComparison.Ordinal) || ToolCut(line);
            }
        }
        catch (PhaseOutputUnreadException)
        {
            // What it said cannot be read, so nothing says that it ended itself, nor that it did not.
            return new(Cut: true, Killed: making && ChildEnd.Killed(phase.ExitCode));
        }

        var ended = Took.IsMatch(last);
        var began = making || first is null || char.IsWhiteSpace(first[0]);

        return new(cut || !ended, began && (ChildEnd.Killed(phase.ExitCode) || (phase.ExitCode == 1 && !ended && !said)));
    }

    /// <summary>Whether <paramref name="line"/> says that a tool exited as one that was killed, or crashed, does.</summary>
    private static bool ToolCut(string line)
    {
        if (!ToolExited.Any(error => line.Contains(error, StringComparison.Ordinal)))
        {
            return false;
        }

        // The project it was run for follows in brackets.
        var project = line.LastIndexOf(" [", StringComparison.Ordinal);

        return LastNumber.Match(project < 0 ? line : line[..project]) is { Success: true } code
            && int.TryParse(code.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exited)
            && ChildEnd.Cut(exited);
    }
}
