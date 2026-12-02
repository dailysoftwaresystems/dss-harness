using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a command starts one of Python's modules: by Python's program, with the options Python takes before the module,
/// then <c>-m</c> and the module's name. The one owner of reading Python's own command line for the strategies of its test
/// runners (pytest's, unittest's).
/// </summary>
internal static class PythonStart
{
    /// <summary>The programs Python is started by, however its version is spelled.</summary>
    private static readonly Regex Program = LinearRegex.Compile(@"^python(\d+(\.\d+)*)?$");

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("-X -W --check-hash-based-pycs"),
        Flags = RunnerOptions.Set("-B -I -E -O -q -s -u -v -x -P -b"),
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

        var name = Path.GetFileName(command.Program.Replace('\\', '/'));
        var stem = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

        if (!Program.IsMatch(stem.ToLowerInvariant()))
        {
            return null;
        }

        var before = command.Arguments.ToList().FindIndex(argument => argument == "-m");

        return before >= 0 && command.Arguments.ElementAtOrDefault(before + 1) == module
            && Options.Read([.. command.Arguments.Take(before)]) is { Unclear: null, Ended: false, Targets.Count: 0 } read
            && read.Options.All(option => Options.Flags.Contains(option.Name) || Options.Valued.Contains(option.Name))
            ? new RunnerStart { Program = command.Program, Before = [.. command.Arguments.Take(before + 2)], Own = [.. command.Arguments.Skip(before + 2)] }
            : null;
    }

    /// <summary>Python's own options of a start <see cref="Of"/> read: what comes before <c>-m</c> and the module.</summary>
    /// <param name="start">The start, as <see cref="Of"/> read it.</param>
    public static IReadOnlyList<string> OptionsOf(RunnerStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        return [.. start.Before.Take(start.Before.Count - 2)];
    }
}
