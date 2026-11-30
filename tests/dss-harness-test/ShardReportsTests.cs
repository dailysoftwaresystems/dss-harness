using DssHarness.Core.FileSystem;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>What a shard's reports are read as: every one its own run wrote, in its own directory, and why any was not.</summary>
public sealed class ShardReportsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    /// <summary>Every report of the directory is read, those below it too, in the order of their paths, and no other file.</summary>
    [Fact]
    public void EveryReportIsRead_InOrder_AndNothingElse()
    {
        Write("results/b.xml", "second");
        Write("results/a/z.xml", "first");
        Write("results/c.trx", "another runner's");
        Write("elsewhere/d.xml", "another run's");

        var (tests, problem) = Read(_harness.FileSystem);

        Assert.Null(problem);
        Assert.Equal(["first", "second"], tests);
    }

    /// <summary>A report that is a link is never read, nor one a link stands on the way to: what is read is what the run wrote.</summary>
    [Fact]
    public void AReportThatIsALink_IsNeverRead()
    {
        var elsewhere = Write("elsewhere/real.xml", "another run's");

        Write("results/a.xml", "its own");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(_temp.Combine("results", "b.xml"), elsewhere));

        var (tests, problem) = Read(_harness.FileSystem);

        Assert.Equal(["its own"], tests);
        Assert.StartsWith("its report 'b.xml' could not be read: ", problem, StringComparison.Ordinal);
    }

    /// <summary>One report that cannot be opened is said, once, and every other is read all the same.</summary>
    [Fact]
    public void AReportThatCannotBeOpened_IsSaid_AndTheOthersAreRead()
    {
        Write("results/refused/a.xml", "unread");
        Write("results/z.xml", "read");

        var (tests, problem) = Read(new Refusing(_harness.FileSystem, "refused"));

        Assert.Equal(["read"], tests);
        Assert.Equal("its report 'refused/a.xml' could not be read: Access is denied", problem);
    }

    /// <summary>A directory that holds no report, and one that is gone, hold none of the tests that ran.</summary>
    [Fact]
    public void NoReport_OrNoDirectory_IsSaid()
    {
        Write("results/said.txt", "no report");

        Assert.Equal("it wrote no report of the tests it ran", Read(_harness.FileSystem).Problem);

        Directory.Delete(_temp.Combine("results"), recursive: true);

        Assert.NotNull(Read(_harness.FileSystem).Problem);
    }

    public void Dispose() => _temp.Dispose();

    private string Write(string path, string test)
        => _temp.WriteFile(path, $"<testsuite><testcase name=\"{test}\"/></testsuite>");

    private (IReadOnlyList<string> Tests, string? Problem) Read(IFileSystem files)
    {
        var tests = new List<string>();
        var problem = ShardReports.Read(
            files,
            new ShardRun(new TestCommand("suite", [], new Dictionary<string, string>()), _temp.Combine("results")),
            "*.xml",
            test => tests.Add(test.Name));

        return (tests, problem);
    }

    /// <summary>A file system that may not open anything in the directories of one name, which a report is opened through.</summary>
    private sealed class Refusing(IFileSystem inner, string named) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => Path.GetFileName(directory) == named
                ? throw new UnauthorizedAccessException("Access is denied.")
                : base.Hold(anchor, directory, make, asked);
    }
}
