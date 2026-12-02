using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Text;

namespace DssHarness.Tests;

/// <summary>
/// The reporters the harness gives the runners that write no report of each test themselves - jasmine's, node:test's and
/// unittest's, through each runner's own hook (<see cref="ShardReporters"/>): embedded as their source files are in the
/// repository, written beside a shard's results directory and never inside it, and told where their one file goes by the
/// one variable they name. The events they are told were measured (<c>fixtures/shards/jasmine</c>, <c>node</c>); their
/// text is held here to what a shard's report stands on.
/// </summary>
public sealed class ShardReporterTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Each reporter is embedded under its logical name exactly as its source file is in the repository, with line feeds
    /// alone: what a shard is given is what is read here, and a source changed without its embedding is not possible.
    /// </summary>
    /// <param name="name">Its logical name.</param>
    /// <param name="file">Its source file under the shards.</param>
    [Theory]
    [InlineData(ShardReporters.Jasmine, "jasmine-reporter.cjs")]
    [InlineData(ShardReporters.Node, "node-reporter.mjs")]
    [InlineData(ShardReporters.Unittest, "unittest-runner.py")]
    public void Each_reporter_is_embedded_as_its_source_file(string name, string file)
    {
        var text = ShardReporters.TextOf(name);

        Assert.Equal(File.ReadAllText(Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Core", "Testing", "Shards", "Reporters", file)), text);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
    }

    /// <summary>Each writes exactly one file, where it is told or where its runner's destination names.</summary>
    [Fact]
    public void Each_reporter_writes_one_file()
    {
        Assert.Single(LinearRegex.Compile(@"\bwriteFileSync\(").Matches(ShardReporters.TextOf(ShardReporters.Jasmine)));
        Assert.Single(LinearRegex.Compile(@"\bopen\(").Matches(ShardReporters.TextOf(ShardReporters.Unittest)));
        Assert.Single(LinearRegex.Compile(@"\byield ").Matches(ShardReporters.TextOf(ShardReporters.Node)));
    }

    /// <summary>
    /// jasmine's and unittest's are told where their file goes by the one variable; node:test's, which writes to the
    /// destination its runner names, writes the shape jest's reporter does, which the results reader reads by each test's file.
    /// </summary>
    [Fact]
    public void Where_a_reporter_writes_is_named_by_the_one_variable_or_by_its_runners_destination()
    {
        Assert.Contains(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Jasmine), StringComparison.Ordinal);
        Assert.Contains(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Unittest), StringComparison.Ordinal);
        Assert.DoesNotContain(ShardReporters.ReportVariable, ShardReporters.TextOf(ShardReporters.Node), StringComparison.Ordinal);
        Assert.Contains("testResults", ShardReporters.TextOf(ShardReporters.Node), StringComparison.Ordinal);
    }

    /// <summary>A reporter that is not embedded is said so, and so is a name given as none.</summary>
    [Fact]
    public void A_reporter_that_is_not_embedded_is_said_to_be()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => ShardReporters.TextOf("DssHarness.Core.Testing.Shards.Reporters.Nothing"));

        Assert.Equal("The reporter 'DssHarness.Core.Testing.Shards.Reporters.Nothing' is not embedded in this build.", refused.Message);
        Assert.Throws<ArgumentNullException>(() => ShardReporters.TextOf(null!));
    }

    /// <summary>
    /// A reporter is written beside a run's results directory under its own ending, with the embedded text, and nothing of
    /// it is inside the directory, where every file is taken for a report of the run.
    /// </summary>
    /// <param name="name">Its logical name.</param>
    /// <param name="ending">Its file's ending, with its dot.</param>
    [Theory]
    [InlineData(ShardReporters.Jasmine, ".reporter.cjs")]
    [InlineData(ShardReporters.Node, ".reporter.mjs")]
    public void A_reporter_is_written_beside_the_results_directory_and_never_inside_it(string name, string ending)
    {
        var tests = Shards.Tests(_temp.Path, "jasmine", _ => [], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty)));
        var run = Shards.Next(tests)();

        var written = ShardReporters.Write(tests.Files, run, name, ending);

        Assert.Equal(run.Results + ending, written);
        Assert.Equal(ShardReporters.TextOf(name), File.ReadAllText(written));
        Assert.Empty(Directory.GetFiles(run.Results));
        Assert.Equal(Path.GetDirectoryName(run.Results), Path.GetDirectoryName(written));
    }

    /// <summary>
    /// A module Node.js loads is named by a <c>file:</c> URL, with its blanks escaped, that names the file again; a path that
    /// is none is refused.
    /// </summary>
    [Fact]
    public void A_module_is_given_to_node_by_a_file_url()
    {
        var path = Path.Combine(_temp.Path, "a b", "x.reporter.mjs");
        var url = ShardReporters.UrlOf(path);

        Assert.StartsWith("file:///", url, StringComparison.Ordinal);
        Assert.DoesNotContain(" ", url, StringComparison.Ordinal);
        Assert.Equal(path, new Uri(url).LocalPath);
        Assert.Throws<ArgumentNullException>(() => ShardReporters.UrlOf(null!));
    }
}
