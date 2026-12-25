using DssHarness.Core.Processes;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a command starts one of Python's modules: by Python's program - or Windows' launcher of it, <c>py</c>, after the
/// version it takes as its first word where it is given one - with the options Python takes before the module, then
/// <c>-m</c> and the module's name. The one owner of reading Python's own command line for the strategies of its test
/// runners (pytest's, unittest's), and the one owner of Python's own options (<see cref="ShortValued"/>,
/// <see cref="LongValued"/>, <see cref="ShortFlags"/>, <see cref="LongFlags"/>).
/// </summary>
internal static class PythonStart
{
    /// <summary>
    /// The letters of Python's own short options that take a value, as CPython's getopt reads them
    /// (<c>bBc:dEhiIm:OPqRsStuvVW:xX:?</c>): <c>-c</c>'s and <c>-m</c>'s value ends its options.
    /// </summary>
    internal const string ShortValued = "cmWX";

    /// <summary>The letters of Python's own short options that take none, as CPython's getopt reads them.</summary>
    internal const string ShortFlags = "bBdEhiIOPqRsSuvVx?";

    /// <summary>Python's own long options that take a value.</summary>
    internal static readonly IReadOnlyList<string> LongValued = ["--check-hash-based-pycs"];

    /// <summary>Python's own long options that take none.</summary>
    internal static readonly IReadOnlyList<string> LongFlags = ["--help", "--help-env", "--help-xoptions", "--help-all", "--version"];

    /// <summary>The name of Windows' launcher of Python that runs it in its console, which takes the version it runs as its first word.</summary>
    private const string Launcher = "py";

    /// <summary>Python's options with which it prints and ends, or stays when its module ends: no module's tests are run past one.</summary>
    private static readonly string[] Stops = ["-h", "-?", "-i", "-V", "--help", "--help-env", "--help-xoptions", "--help-all", "--version"];

    private static readonly RunnerOptions Options = new()
    {
        // Python is handed no target of its own: what follows -m is its module's.
        Place = TargetPlace.Unsaid,
        Valued = ShortValued.Select(letter => $"-{letter}").Concat(LongValued).ToHashSet(StringComparer.Ordinal),
        Flags = ShortFlags.Select(letter => $"-{letter}").Concat(LongFlags).Except(Stops, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal),
    };

    /// <summary>
    /// How <paramref name="command"/> starts the module <paramref name="module"/>: Python's program, the version Windows'
    /// launcher takes first where it is that and is given one (<see cref="ProgramTable.LaunchesVersion"/>), its own options
    /// up to and including <c>-m module</c>, and the module's arguments; null where its program is another, where no <c>-m</c> names the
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

        // The launcher's version, its first word, is its own: Python's options follow it.
        var version = IsLauncher(command.Program) && command.Arguments is [var first, ..] && ProgramTable.LaunchesVersion(first) ? 1 : 0;
        var arguments = new WordsFrom(command.Arguments, version);
        var before = ModuleAt(arguments);

        return before >= 0 && arguments.ElementAtOrDefault(before + 1) == module
            && Options.Read([.. arguments.Take(before)]) is { Unclear: null, Ended: false, Targets.Count: 0 } read
            && read.Options.All(option => Options.Flags.Contains(option.Name) || Options.Valued.Contains(option.Name))
            ? new RunnerStart { Program = command.Program, Before = [.. command.Arguments.Take(version + before + 2)], Own = [.. command.Arguments.Skip(version + before + 2)] }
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
    /// Whether <paramref name="program"/> is Python's: by its name as a program's is read (<see cref="ProgramTable.Name"/>),
    /// in any case and with its version after it (<see cref="ProgramTable.IsVersionOf"/>), or Windows' launcher of it that
    /// runs it in its console, <c>py</c> - the program whose words <see cref="Of"/> reads for a module's tests.
    /// </summary>
    /// <param name="program">The program, by its name or its path.</param>
    public static bool Reads(string program)
    {
        ArgumentNullException.ThrowIfNull(program);

        return ProgramTable.IsVersionOf(ProgramTable.Name(program), "python") || IsLauncher(program);
    }

    /// <summary>Whether <paramref name="program"/> is Windows' launcher of Python, by its name as a program's is read, in any case.</summary>
    private static bool IsLauncher(string program) => ProgramTable.IsNamed(program, Launcher);

    /// <summary>Python's own options of a start <see cref="Of"/> read - the launcher's version first where it took one: what comes before <c>-m</c> and the module.</summary>
    /// <param name="start">The start, as <see cref="Of"/> read it.</param>
    public static IReadOnlyList<string> OptionsOf(RunnerStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        return [.. start.Before.Take(start.Before.Count - 2)];
    }
}
