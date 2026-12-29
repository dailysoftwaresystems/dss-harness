using System.Globalization;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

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

    /// <summary>unittest's, the program <c>python -c</c> runs in the place of <c>python -m unittest</c>.</summary>
    public const string Unittest = "DssHarness.Core.Testing.Shards.Reporters.Unittest";

    /// <summary>The environment variable each is told by where its one file goes.</summary>
    public const string ReportVariable = "DSSHARNESS_REPORT";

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
