using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which of a project's files Python itself cannot compile, all told in one pass: its standard library's <c>compileall</c>, run by the
/// project's own interpreter, which compiles each file and imports none, and writes what it makes into a folder of the graph's
/// own. A checker stops at the first file it cannot parse, and would else name one a run.
/// </summary>
internal static class PythonCompile
{
    /// <summary>What it writes before each file it cannot compile, whose name follows as Python writes a text.</summary>
    private const string Error = "*** Error compiling ";

    /// <summary>The interpreter's arguments: apart from the tree and the user's own packages, so no file of the tree stands in for one of its library's.</summary>
    /// <param name="made">The folder what it makes is written to, full.</param>
    /// <param name="list">The file that lists the files to compile, one a line, full.</param>
    public static IReadOnlyList<string> Arguments(string made, string list) => ["-I", "-X", $"pycache_prefix={made}", "-m", "compileall", "-q", "-f", "-i", list];

    /// <summary>The files its output names, as it was given them; a name written in a way this reader does not know is none, and the checker names that file itself.</summary>
    /// <param name="output">What it wrote to its output.</param>
    public static IReadOnlyCollection<string> Broken(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        return [.. output.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith(Error, StringComparison.Ordinal)).Select(line => Quoted(line[Error.Length..])).OfType<string>()];
    }

    /// <summary>The text Python wrote as <paramref name="written"/>, in its quotes, three dots after them; null where it is not so written.</summary>
    private static string? Quoted(string written)
    {
        if (written is not ['\'' or '"', ..] || !written.EndsWith($"{written[0]}...", StringComparison.Ordinal) || written.Length < 5)
        {
            return null;
        }

        var text = new System.Text.StringBuilder();

        for (var at = 1; at < written.Length - 4; at++)
        {
            if (written[at] == '\\' && (++at >= written.Length - 4 || written[at] is not ('\\' or '\'' or '"')))
            {
                return null;
            }

            text.Append(written[at]);
        }

        return text.ToString();
    }
}

/// <summary>The settings Python's programs run with for the graph: no file of theirs written in the tree, nothing fetched by an installer one of them starts, their output UTF-8, and the folder they run in never a place their own modules are looked for in.</summary>
internal static class PythonChildren
{
    /// <summary>The settings.</summary>
    public static IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["PYTHONDONTWRITEBYTECODE"] = "1",
        ["PYTHONSAFEPATH"] = "1",
        ["PYTHONUTF8"] = "1",
        ["NO_COLOR"] = "1",
        ["PIP_NO_INDEX"] = "1",
        ["UV_OFFLINE"] = "1",
    };

    /// <summary>Runs one of them, held as what a tree's toolchain starts is, for it may run code the project holds (<see cref="GraphToolchain"/>): its result, or why it could not be started or did not end.</summary>
    /// <param name="runner">Starts it.</param>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="folder">The folder it runs in, full.</param>
    /// <param name="settings">Settings beside <see cref="Settings"/>; one with no value is one it runs without.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static async Task<(ProcessResult? Result, string? Failed)> RunAsync(
        IProcessRunner runner, string program, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string?> settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var environment = ResolverChildren.Environment(null, Settings);

        // What the tool's own environment says of Python is the user's shell's, and none of the project's.
        foreach (var name in (string[])["PYTHONPATH", "MYPYPATH", "MYPY_NUM_WORKERS", "PYTEST_ADDOPTS", "PYTEST_PLUGINS", "PYTEST_DEBUG"])
        {
            environment[name] = null;
        }

        foreach (var (name, value) in settings)
        {
            environment[name] = value;
        }

        var (result, failed) = await ResolverChildren.RunAsync(
            runner,
            new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = folder, Environment = environment, Contained = true },
            cancellationToken).ConfigureAwait(false);

        // A checker that finds errors ends with a code that is no failure of its own: whoever asked reads it.
        return result is null || result.TimedOut ? (null, failed) : (result, null);
    }
}
