using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The reporters the harness gives a runner that writes no report of each test itself, through that runner's own hook:
/// each is embedded in this build, written beside a shard's results directory as the strategy that gives it starts the
/// shard, and writes exactly one file in a form the results readers already read. The one owner of where they are kept
/// and of how they are handed out.
/// </summary>
internal static class ShardReporters
{
    /// <summary>What a URL's path holds as itself beside letters and digits, the slash that parts it among them.</summary>
    private const string Plain = "-._~!$&'()*+,;=:@/";

    /// <summary>Jasmine's, a CommonJS module its <c>--reporter=</c> loads.</summary>
    public const string Jasmine = "DssHarness.Core.Testing.Shards.Reporters.Jasmine";

    /// <summary>node:test's, an ES module its <c>--test-reporter=</c> loads by a <c>file:</c> URL.</summary>
    public const string Node = "DssHarness.Core.Testing.Shards.Reporters.Node";

    /// <summary>What Node.js loads first as a runner of its is asked how many workers it has (<see cref="ManyProcessors"/>).</summary>
    public const string NodeProcessors = "DssHarness.Core.Testing.Shards.Reporters.NodeProcessors";

    /// <summary>vitest's, an ES module its <c>--reporter=</c> loads in a run of no file: which projects are limited to one worker.</summary>
    public const string VitestWorkers = "DssHarness.Core.Testing.Shards.Reporters.VitestWorkers";

    /// <summary>Playwright's, a CommonJS module its <c>--reporter=</c> loads beside its own as it lists: which projects are limited to one worker.</summary>
    public const string PlaywrightWorkers = "DssHarness.Core.Testing.Shards.Reporters.PlaywrightWorkers";

    /// <summary>pytest's, a plugin its <c>-p</c> loads as it lists: which tests pytest-xdist's groups keep in one process.</summary>
    public const string PytestGroups = "DssHarness.Core.Testing.Shards.Reporters.PytestGroups";

    /// <summary>unittest's, the program <c>python -c</c> runs in the place of <c>python -m unittest</c>.</summary>
    public const string Unittest = "DssHarness.Core.Testing.Shards.Reporters.Unittest";

    /// <summary>The environment variable each is told by where its one file goes.</summary>
    public const string ReportVariable = "DSSHARNESS_REPORT";

    private const string NodeOptions = "NODE_OPTIONS";

    /// <summary>
    /// <paramref name="asked"/> on a machine of many processors, as its Node.js is told: a runner that has as many workers
    /// as its machine has processors then answers one only where its author says one. For what lists and asks alone.
    /// </summary>
    /// <param name="tests">The leg's tests, below whose results the module is written.</param>
    /// <param name="asked">The command that asks.</param>
    /// <param name="cancellationToken">Ends the write.</param>
    public static TestCommand ManyProcessors(SplitTests tests, TestCommand asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(asked);

        var module = Path.Combine(tests.Results, "node-processors.cjs");
        var environment = new EnvironmentVariables(asked.Environment);
        var before = environment.TryGetValue(NodeOptions, out var given) ? given : tests.Variable(NodeOptions);

        tests.Write(module, TextOf(NodeProcessors), cancellationToken);

        // Node reads the variable itself: a word in quotes, in which a backslash escapes what follows it.
        environment[NodeOptions] = $"{(string.IsNullOrEmpty(before) ? string.Empty : before + " ")}--require \"{module.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

        return asked with { Environment = environment };
    }

    /// <summary>The names a reporter wrote as a JSON array; <see langword="null"/> where <paramref name="json"/> is none of texts alone.</summary>
    /// <param name="json">What it wrote.</param>
    public static IReadOnlyList<string>? NamesIn(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            return NamesOf(JsonDepth.ParseNode(json));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The names a reporter wrote for each of what it names, as a JSON object of arrays; <see langword="null"/> where <paramref name="json"/> is no such object.</summary>
    /// <param name="json">What it wrote.</param>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>>? NamesOfEach(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            if (JsonDepth.ParseNode(json) is not JsonObject held)
            {
                return null;
            }

            var named = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

            foreach (var (name, value) in held)
            {
                Work.Step();

                if (NamesOf(value) is not { } names)
                {
                    return null;
                }

                named[name] = names;
            }

            return named;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<string>? NamesOf(JsonNode? held)
        => held is JsonArray listed && listed.Select(ResultFiles.TextOf).OfType<string>().ToList() is var names && names.Count == listed.Count ? names : null;

    /// <summary>A reporter's text, as it is embedded.</summary>
    /// <param name="name">Its logical name.</param>
    public static string TextOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var stream = typeof(ShardReporters).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The reporter '{name}' is not embedded in this build.");

        return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }

    /// <summary>
    /// A reporter written beside <paramref name="run"/>'s results directory, where nothing is a report, under its own
    /// ending: the path it was written to.
    /// </summary>
    /// <param name="tests">The tests the run is of, below whose root its results are.</param>
    /// <param name="run">The run it is given to.</param>
    /// <param name="name">Its logical name.</param>
    /// <param name="ending">Its file's ending, with its dot.</param>
    public static string Write(SplitTests tests, ShardRun run, string name, string ending)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(ending);

        var path = run.Results + ending;

        tests.Write(path, TextOf(name), CancellationToken.None);

        return path;
    }

    /// <summary>
    /// <paramref name="path"/> as the <c>file:</c> URL Node.js loads a module by, read back to it by Node's own reading of one
    /// (<c>fileURLToPath</c>): every byte of its UTF-8 but a URL's plain characters and <c>/</c> escaped - a blank, a
    /// <c>%</c>, a <c>#</c>, a <c>?</c>, a letter beyond ASCII - so nothing of it is read as anything but the path. Its form
    /// is its own, whatever machine writes the command: a drive's or a share's is Windows', where either slash parts it,
    /// and any other POSIX's, where a backslash is a character of a name.
    /// </summary>
    /// <param name="path">The module's path, whole.</param>
    public static string UrlOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        var share = path.StartsWith(@"\\", StringComparison.Ordinal);
        var drive = path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':';
        var url = new StringBuilder(share ? "file:" : drive ? "file:///" : "file://");

        foreach (var part in Encoding.UTF8.GetBytes(share || drive ? SpeltPath.WindowsForward(path) : path))
        {
            if (part < 0x80 && (char.IsAsciiLetterOrDigit((char)part) || Plain.Contains((char)part, StringComparison.Ordinal)))
            {
                url.Append((char)part);
            }
            else
            {
                url.Append('%').Append(part.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return url.ToString();
    }
}
