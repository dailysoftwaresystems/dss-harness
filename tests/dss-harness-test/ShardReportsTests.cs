using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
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

    /// <summary>
    /// What its runner merged the reports into repeats every test among them: named by the strategy, the folder is read of
    /// none, and a folder of a like name is read all the same; named by none, the reader cannot tell a merge from the
    /// reports it repeats.
    /// </summary>
    [Fact]
    public void AMergeOfTheReports_IsReadOfNone()
    {
        Write("results/b.xml", "second");
        Write("results/a/z.xml", "first");
        Write("results/merged/merged-1.xml", "first");
        Write("results/merged/merged-2.xml", "second");
        Write("results/mergedly/c.xml", "near");

        var merged = new List<string>();

        Assert.Null(ShardReports.Read(
            _harness.FileSystem,
            Run(),
            "*.xml",
            new SourceFiles(_harness.FileSystem, _temp.Path),
            test => merged.Add(test.Name),
            "merged"));
        Assert.Equal(["first", "second", "near"], merged);

        Assert.Equal(["first", "second", "first", "second", "near"], Read(_harness.FileSystem).Tests);
    }

    /// <summary>
    /// A report that is a link is never read, nor one a link stands on the way to: what is read is what the run wrote. The
    /// link is the leg's own work, which the one owner of a failure in a leg's place answers as the leg failing, naming it.
    /// </summary>
    [Fact]
    public void AReportThatIsALink_IsNeverRead()
    {
        var elsewhere = Write("elsewhere/real.xml", "another run's");

        Write("results/a.xml", "its own");
        var link = _temp.Combine("results", "b.xml");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, elsewhere));
        var tests = new List<string>();

        var raised = Assert.Throws<HarnessException>(() => ShardReports.Read(_harness.FileSystem, Run(), "*.xml", new SourceFiles(_harness.FileSystem, _temp.Path), test => tests.Add(test.Name)));

        Assert.Equal(["its own"], tests);
        Assert.Equal(HarnessExit.CommandFailed, raised.ExitCode);
        var met = Assert.IsType<LinkOnTheWayException>(raised.InnerException);
        Assert.Equal($"What a run of the leg's tests wrote at '{link}' could not be read: {ReportText.Sentence(met.Message)}", raised.Message);
    }

    /// <summary>
    /// Of a run that says which file its report is, that one is read and no other, though another is there that would be
    /// read as one; where it is not there, the run wrote none.
    /// </summary>
    [Fact]
    public void TheOneFileARunsReportIs_IsReadAlone()
    {
        Write("results/coverage.xml", "covered");

        Assert.Equal("it wrote no report of the tests it ran", Read(_harness.FileSystem, _temp.Combine("results", "below", "its.xml")).Problem);

        Write("results/below/its.xml", "its own");

        var (tests, problem) = Read(_harness.FileSystem, _temp.Combine("results", "below", "its.xml"));

        Assert.Null(problem);
        Assert.Equal(["its own"], tests);
    }

    /// <summary>Each test's source file is named as the leg's are, from where its tests start, however the report names it.</summary>
    [Fact]
    public void EachTestsSourceFile_IsNamedAsTheLegsAre()
    {
        var named = new List<string?>();

        _temp.WriteFile(
            "results/jest.json",
            $$"""
            {"testResults":[{"name":{{System.Text.Json.JsonSerializer.Serialize(_temp.Combine("src", "a.test.js"))}},"assertionResults":[{"fullName":"adds","status":"passed"}]}]}
            """);

        Assert.Null(ShardReports.Read(_harness.FileSystem, Run(), "*.json", new SourceFiles(_harness.FileSystem, _temp.Path), test => named.Add(test.Source)));
        Assert.Equal(["src/a.test.js", "src/a.test.js"], named);
    }

    /// <summary>
    /// A test of a run given one file alone, whose report names no test's file, is of that file, named as the leg's are; a
    /// test its report names a file of keeps its own.
    /// </summary>
    [Fact]
    public void ATestOfARunGivenOneFile_IsOfThatFile_WhereItsReportNamesNone()
    {
        var named = new List<string?>();

        _temp.WriteFile(
            "results/cypress.xml",
            """<testsuites><testsuite name="Root Suite"><testcase name="adds" classname="adds"/><testcase name="placed" file="src/other.cy.js"/></testsuite></testsuites>""");

        Assert.Null(ShardReports.Read(
            _harness.FileSystem,
            Run() with { Source = "./cypress/e2e/a.cy.js" },
            "*.xml",
            new SourceFiles(_harness.FileSystem, _temp.Path),
            test => named.Add(test.Source)));
        Assert.Equal(["cypress/e2e/a.cy.js", "src/other.cy.js"], named);
    }

    /// <summary>
    /// A report is each shard's own only under the results directory, from where the tests start or where its runner reads
    /// a relative path; where it is, is said whole.
    /// </summary>
    [Fact]
    public void AReportIsEachShardsOwn_OnlyUnderTheResultsDirectory()
    {
        var tests = Shards.Tests(_temp.Path, "suite", _ => [], new Answers((_, _) => new ShardAnswer(0, string.Empty, string.Empty)));
        var below = Path.GetRelativePath(_temp.Combine("web"), Path.Combine(tests.Results, "r.xml"));

        Assert.Null(ShardReports.Apart(tests, Path.Combine(tests.Results, "r.xml")));
        Assert.Null(ShardReports.Apart(tests, below, "web"));
        Assert.Equal(
            "its args write a report to 'r.xml', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own",
            ShardReports.Apart(tests, "r.xml"));
        Assert.Equal(_temp.Combine("r.xml"), ShardReports.At(tests, "r.xml"));
        Assert.Equal(Path.Combine(tests.Results, "r.xml"), ShardReports.At(tests, below, "web"));
    }

    /// <summary>
    /// A report the disk would not give is no report the run wrote that could not be read whole: the harness met a file
    /// failure, and the read ends in its code through the one owner of a failure in a leg's place, naming the report, the
    /// failure kept as the cause - never said as the leg's tests not known whole.
    /// </summary>
    [Fact]
    public void AReportTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NamingIt()
    {
        Write("results/refused/a.xml", "unread");
        Write("results/z.xml", "read");
        var tests = new List<string>();
        var files = new Refusing(_harness.FileSystem, "refused");

        var raised = Assert.Throws<HarnessException>(() => ShardReports.Read(files, Run(), "*.xml", new SourceFiles(files, _temp.Path), test => tests.Add(test.Name)));

        Assert.Empty(tests);
        Assert.Equal(
            (HarnessExit.FileFailed, $"What a run of the leg's tests wrote at '{_temp.Combine("results", "refused", "a.xml")}' could not be read: Access is denied."),
            (raised.ExitCode, raised.Message));
        Assert.IsType<UnauthorizedAccessException>(raised.InnerException);
    }

    /// <summary>
    /// A results directory, or the one file a run says its report is, that could not be looked at is no directory the run
    /// removed nor a report it did not write: the harness met a file failure, and the read ends in its code, naming it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AResultsDirectoryOrTheOneReport_ThatCouldNotBeLookedAt_EndsInTheCodeOfAFileFailure(bool one)
    {
        Write("results/a.xml", "unread");
        var looked = one ? _temp.Combine("results", "report.xml") : _temp.Combine("results");
        var files = new UnlookedAt(_harness.FileSystem, looked);

        var raised = Assert.Throws<HarnessException>(() => ShardReports.Read(
            files,
            Run() with { Report = one ? looked : null },
            "*.xml",
            new SourceFiles(files, _temp.Path),
            _ => Assert.Fail("No test is read where the harness could not look.")));

        Assert.Equal(
            (HarnessExit.FileFailed, $"What a run of the leg's tests wrote at '{looked}' could not be read: the device is not ready."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A report one of whose strings is no Unicode text - half of a surrogate pair escaped alone, as JavaScript writes a lone
    /// one - is said by its path, the tests before that string given, and nothing is thrown.
    /// </summary>
    [Fact]
    public void AReportOfAStringThatIsNoUnicodeText_IsSaid_AndNothingIsThrown()
    {
        _temp.WriteFile(
            "results/report.json",
            """{"testResults":[{"name":"a","assertionResults":[{"fullName":"adds","status":"passed"}]},{"name":"b","assertionResults":[{"fullName":"adds \ud800","status":"passed"}]}]}""");

        var tests = new List<string>();
        var problem = ShardReports.Read(_harness.FileSystem, Run(), "*.json", new SourceFiles(_harness.FileSystem, _temp.Path), test => tests.Add(test.Name));

        Assert.Equal(["adds", "a"], tests);
        Assert.Equal(
            "its report 'report.json' could not be read whole: it is no whole JSON document: a string of it is no Unicode text: half of a "
                + "surrogate pair stands alone in it, or a byte that is no UTF-8 does",
            problem);
    }

    /// <summary>
    /// A directory that holds no report, one the run's own work removed, and one it put a file in the place of, hold none of
    /// the tests that ran: said alike, never a failure of the harness's.
    /// </summary>
    [Fact]
    public void NoReport_OrNoDirectory_IsSaid()
    {
        Write("results/said.txt", "no report");

        Assert.Equal("it wrote no report of the tests it ran", Read(_harness.FileSystem).Problem);

        Directory.Delete(_temp.Combine("results"), recursive: true);

        Assert.Equal("it wrote no report of the tests it ran", Read(_harness.FileSystem).Problem);

        _temp.WriteFile("results", "a file\n");

        Assert.Equal("it wrote no report of the tests it ran", Read(_harness.FileSystem).Problem);
    }

    public void Dispose() => _temp.Dispose();

    private string Write(string path, string test)
        => _temp.WriteFile(path, $"<testsuite><testcase name=\"{test}\"/></testsuite>");

    private ShardRun Run() => new(new TestCommand("suite", [], new EnvironmentVariables()), _temp.Combine("results"));

    private (IReadOnlyList<string> Tests, string? Problem) Read(IFileSystem files, string? report = null)
    {
        var tests = new List<string>();
        var problem = ShardReports.Read(
            files,
            Run() with { Report = report },
            "*.xml",
            new SourceFiles(files, _temp.Path),
            test => tests.Add(test.Name));

        return (tests, problem);
    }

    /// <summary>A file system that could not look at what is at one path.</summary>
    private sealed class UnlookedAt(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string asked)
            => string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.Ordinal) ? throw new IOException("the device is not ready") : base.KindOf(asked);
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
