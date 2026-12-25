using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A file mypy did not read, with what it said of it.</summary>
/// <param name="Path">The file, as mypy names it, with forward separators.</param>
/// <param name="Line">The line it named; 0 where it named none.</param>
/// <param name="Said">Its own words.</param>
internal sealed record MypyBlocked(string Path, int Line, string Said);

/// <summary>What a run of mypy came to (<see cref="MypyCommand.Read"/>), one of the four below.</summary>
internal abstract record MypyOutcome
{
    private MypyOutcome()
    {
    }

    /// <summary>It checked every file it was given, whatever errors it found in them: its answers are in its cache.</summary>
    public sealed record Checked : MypyOutcome;

    /// <summary>It stopped at a file it cannot parse, before it answered of any: the run is made again with an empty file in its place.</summary>
    /// <param name="File">The file.</param>
    public sealed record Unparsed(MypyBlocked File) : MypyOutcome;

    /// <summary>It stopped at a file whose module another it was given has the name of: the run is made again without it, and it is given to a run of its own.</summary>
    /// <param name="File">The file it named second.</param>
    public sealed record Named(MypyBlocked File) : MypyOutcome;

    /// <summary>It answered of no file, with why: what it said, or that it said nothing this reader knows.</summary>
    /// <param name="Why">Why, to follow a colon.</param>
    public sealed record Failed(string Why) : MypyOutcome;
}

/// <summary>
/// How mypy is asked for its references, and what its end says. One run that ends by itself, never its daemon: with the project's
/// own configuration, or none where the project has none - never the user's own - and besides it what the answers are written by:
/// a cache of the graph's own in files of JSON, the references with it, and the bodies of functions with no annotation looked into
/// too, which finds errors the project did not ask for and which nobody is shown; each file named by where it stands in the folders
/// of the run's path (<see cref="PythonModules"/>), whatever package the project's configuration says it is of.
/// </summary>
internal static class MypyCommand
{
    /// <summary>The option that writes the references: hidden from mypy's help, and said by its source to be experimental.</summary>
    public const string Export = "--export-ref-info";

    /// <summary>
    /// The options that say in what form the cache is written, which a version of mypy that knows no other form does not take: left
    /// out where it says so of one (<see cref="Untaken"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> Forms = ["--no-sqlite-cache", "--no-fixed-format-cache", "--no-native-parser"];

    /// <summary>mypy's code of an error that a file cannot be parsed.</summary>
    private const string Syntax = "syntax";

    /// <summary>What mypy says of a file whose module's name another file it was given has.</summary>
    private const string Duplicate = "Duplicate module named ";

    /// <summary>What mypy says of an option it does not take, before the options.</summary>
    private const string Unrecognized = "error: unrecognized arguments: ";

    /// <summary>mypy's arguments, each one line of the file it is handed them in, so no length of a command line bounds them.</summary>
    /// <param name="configuration">The file of the project's configuration of mypy, full; null where it has none.</param>
    /// <param name="cache">The folder of the graph's own its answers are written to, full.</param>
    /// <param name="reads">The interpreter whose packages it reads, full; null for its own.</param>
    /// <param name="platform">The platform whose code it looks at; null for the one the configuration says, else the machine's.</param>
    /// <param name="files">The files to check, from the folder it runs in or full.</param>
    /// <param name="forms">Those of <see cref="Forms"/> it takes.</param>
    /// <param name="unparsed">The files it cannot parse, as mypy names them.</param>
    /// <param name="empty">An empty file, full, read in the place of each of <paramref name="unparsed"/>.</param>
    public static IReadOnlyList<string> Arguments(string? configuration, string cache, string? reads, string? platform, IEnumerable<string> files, IReadOnlyList<string> forms, IReadOnlyCollection<string> unparsed, string empty)
    {
        ArgumentException.ThrowIfNullOrEmpty(cache);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(forms);
        ArgumentNullException.ThrowIfNull(unparsed);
        ArgumentException.ThrowIfNullOrEmpty(empty);

        return
        [
            $"--config-file={configuration}",
            $"--cache-dir={cache}",
            Export,
            "--check-untyped-defs",
            "--explicit-package-bases",
            "--namespace-packages",
            "--output=json",
            "--no-error-summary",
            .. reads is null ? [] : (string[])[$"--python-executable={reads}"],
            .. platform is null ? [] : (string[])[$"--platform={platform}"],
            .. forms,
            .. unparsed.SelectMany(file => new[] { "--shadow-file", Word(file), empty }),
            .. files.Select(Word),
        ];
    }

    /// <summary>
    /// The options mypy said it does not take, where it ended for that; null where it did not. One of <see cref="Forms"/> is left out
    /// and the run made again; any other, <see cref="Export"/> among them, is a mypy that cannot be asked.
    /// </summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    public static IReadOnlyList<string>? Untaken(int exit, string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return exit == 2 && error.IndexOf(Unrecognized, StringComparison.Ordinal) is var at and >= 0
            ? Line(error[(at + Unrecognized.Length)..]).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : null;
    }

    /// <summary>
    /// What the run that ended with <paramref name="exit"/> came to: mypy ends 0 where it found no error and 1 where it found some,
    /// with every file checked, and 2 where it stopped before that, with the error it stopped at. Any other end is a failure, as is
    /// a 2 whose error is not one of a file this reader knows how to go on without.
    /// </summary>
    /// <param name="exit">Its exit code.</param>
    /// <param name="output">What it wrote to its output: an error a line, each an object of JSON.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    public static MypyOutcome Read(int exit, string output, string error)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (exit is 0 or 1)
        {
            // An end of 1 with a trace of Python's own is mypy's crash, not its verdict.
            return error.Contains("Traceback (most recent call last)", StringComparison.Ordinal) || error.Contains("INTERNAL ERROR", StringComparison.Ordinal)
                ? new MypyOutcome.Failed($"mypy failed: {LastLine(error)}")
                : new MypyOutcome.Checked();
        }

        foreach (var line in output.ReplaceLineEndings("\n").Split('\n').Where(line => line.Length > 0))
        {
            Work.Step();

            if (Said(line, out var said, out var code))
            {
                return code == Syntax ? new MypyOutcome.Unparsed(said)
                    : said.Said.StartsWith(Duplicate, StringComparison.Ordinal) ? new MypyOutcome.Named(said)
                    : new MypyOutcome.Failed($"mypy stopped at '{said.Path}': {said.Said}");
            }
        }

        return new MypyOutcome.Failed(LastLine(error) is { Length: > 0 } last ? $"mypy ended with {exit}: {last}" : $"mypy ended with {exit} and said nothing");
    }

    /// <summary>The error <paramref name="line"/> of the output says, with its code; false where it is a note or no error of a file.</summary>
    private static bool Said(string line, [NotNullWhen(true)] out MypyBlocked? said, out string? code)
    {
        (said, code) = (null, null);

        try
        {
            var document = JsonDepth.ParseDocument(line);
            var error = document.RootElement;

            if (error.ValueKind != JsonValueKind.Object || Text(error, "severity") != "error" || Text(error, "file") is not { Length: > 0 } file || Text(error, "message") is not { Length: > 0 } message)
            {
                return false;
            }

            code = Text(error, "code");
            said = new(PathContainment.Forward(file), error.TryGetProperty("line", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out var number) && number > 0 ? number : 0, message);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A file's path as an argument that can be read as no option, nor as a file of arguments.</summary>
    private static string Word(string file) => file is ['-' or '@', ..] ? $"./{file}" : file;

    private static string? Text(JsonPart holder, string name)
        => holder.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    private static string Line(string text) => text.ReplaceLineEndings("\n").Split('\n')[0];

    private static string LastLine(string text) => text.ReplaceLineEndings("\n").Split('\n').LastOrDefault(line => !string.IsNullOrWhiteSpace(line))?.Trim() ?? string.Empty;
}
