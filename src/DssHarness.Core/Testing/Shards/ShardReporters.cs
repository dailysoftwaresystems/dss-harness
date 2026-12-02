using System.Text;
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
    /// <param name="files">The file system the run's results are on.</param>
    /// <param name="run">The run it is given to.</param>
    /// <param name="name">Its logical name.</param>
    /// <param name="ending">Its file's ending, with its dot.</param>
    public static string Write(IFileSystem files, ShardRun run, string name, string ending)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(ending);

        var path = run.Results + ending;

        files.WriteAllTextAtomic(path, TextOf(name));

        return path;
    }

    /// <summary><paramref name="path"/> as the URL Node.js loads a module by: with a <c>file:</c> scheme and its spaces escaped.</summary>
    /// <param name="path">The module's path, whole.</param>
    public static string UrlOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return new Uri(path).AbsoluteUri;
    }
}
