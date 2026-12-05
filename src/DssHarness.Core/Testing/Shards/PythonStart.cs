using DssHarness.Core.Agents.Policy;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a command starts one of Python's modules: by Python's program, with the options Python takes before the module,
/// then <c>-m</c> and the module's name. The one owner of reading Python's own command line for the strategies of its test
/// runners (pytest's, unittest's), by the one owner of Python's options (<see cref="CommandAnalysis.PythonValued"/>,
/// <see cref="CommandAnalysis.PythonFlags"/>).
/// </summary>
internal static class PythonStart
{
    /// <summary>Python's options with which it prints and ends, or stays when its module ends: no module's tests are run past one.</summary>
    private static readonly string[] Stops = ["-h", "-?", "-i", "-V", "--help", "--help-env", "--help-xoptions", "--help-all", "--version"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = CommandAnalysis.PythonValued.ToHashSet(StringComparer.Ordinal),
        Flags = CommandAnalysis.PythonFlags.Except(Stops, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal),
    };

    /// <summary>
    /// How <paramref name="command"/> starts the module <paramref name="module"/>: Python's program, its own options up to and
    /// including <c>-m module</c>, and the module's arguments; null where its program is another, where no <c>-m</c> names the
    /// module, or where anything before it is no option of those Python is known by here to take and go on to the module with:
    /// a script, whose arguments <c>-m</c> would be, or an option that runs something else or stops - <c>-c</c>, <c>-V</c>,
    /// <c>-h</c>, <c>-i</c> - or one nothing says takes what follows it.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="module">The module: <c>pytest</c>, <c>unittest</c>.</param>
    public static RunnerStart? Of(TestCommand command, string module)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(module);

        if (!Reads(command.Program))
        {
            return null;
        }

        var before = ModuleAt(command.Arguments);

        return before >= 0 && command.Arguments.ElementAtOrDefault(before + 1) == module
            && Options.Read([.. command.Arguments.Take(before)]) is { Unclear: null, Ended: false, Targets.Count: 0 } read
            && read.Options.All(option => Options.Flags.Contains(option.Name) || Options.Valued.Contains(option.Name))
            ? new RunnerStart { Program = command.Program, Before = [.. command.Arguments.Take(before + 2)], Own = [.. command.Arguments.Skip(before + 2)] }
            : null;
    }

    /// <summary>
    /// Where Python's <c>-m</c> stands among <paramref name="arguments"/>, read as Python reads its own options: before the
    /// first word that is none of them - its script, <c>-</c> for its input, or what a <c>-c</c>'s code is handed - each that
    /// takes a value with it; -1 where none stands there. Read no further: every word after is the module's or the script's.
    /// </summary>
    private static int ModuleAt(IReadOnlyList<string> arguments)
    {
        for (var at = 0; at < arguments.Count; at++)
        {
            var argument = arguments[at];

            if (argument == "-m")
            {
                return at;
            }

            if (argument is "-" or "-c" or "--" || !argument.StartsWith('-'))
            {
                return -1;
            }

            at += Options.Valued.Contains(argument) ? 1 : 0;
        }

        return -1;
    }

    /// <summary>
    /// Whether <paramref name="program"/> is Python's: by its name as a program's is read (<see cref="CommandAnalysis.Name"/>),
    /// in any case and with its version after it (<see cref="CommandAnalysis.IsVersionOf"/>) - the program whose words
    /// <see cref="Of"/> reads for a module's tests.
    /// </summary>
    /// <param name="program">The program, by its name or its path.</param>
    public static bool Reads(string program)
    {
        ArgumentNullException.ThrowIfNull(program);

        return CommandAnalysis.IsVersionOf(CommandAnalysis.Name(program), "python");
    }

    /// <summary>Python's own options of a start <see cref="Of"/> read: what comes before <c>-m</c> and the module.</summary>
    /// <param name="start">The start, as <see cref="Of"/> read it.</param>
    public static IReadOnlyList<string> OptionsOf(RunnerStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        return [.. start.Before.Take(start.Before.Count - 2)];
    }
}
