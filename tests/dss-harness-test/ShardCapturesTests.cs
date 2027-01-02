using System.Text;
using System.Xml.Linq;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the runners that are started by no .NET really listed and reported of a project of tests
/// (<see cref="ShardProjects"/>), read as a leg's shards read it. A capture is only ever what its runner wrote, with where
/// the project stood named as <see cref="ShardCaptures"/> names it: where a runner's is not there, its test here is red, never skipped.
/// </summary>
/// <remarks>
/// Each is of the project's whole run, or of the listing its strategy asks for, in <c>fixtures/shards</c> by the name
/// given here; a listing Playwright wrote of one project's file is named for that project as well. GoogleTest's are of
/// <see cref="ShardProjects.GoogleTest"/>; Catch2's are of <see cref="ShardProjects.Catch2Names"/>, a program its strategy
/// refuses to split, and so are held to that refusal; PHPUnit's are of 13.4.
/// </remarks>
public sealed class ShardCapturesTests : IDisposable
{
    private readonly ShardCaptures _captures = new();

    /// <inheritdoc/>
    public void Dispose() => _captures.Dispose();

    /// <summary>
    /// A runner's listing holds the project's units, its report every test of them, and each of those is one it listed:
    /// what a leg's shards are held to.
    /// </summary>
    /// <param name="folder">Its captures' directory.</param>
    [Theory]
    [InlineData("googletest")]
    [InlineData("jest")]
    [InlineData("vitest")]
    [InlineData("playwright")]
    [InlineData("dart")]
    [InlineData("flutter")]
    [InlineData("phpunit")]
    public async Task What_a_runner_reports_is_what_it_listed(string folder)
    {
        var capture = _captures.Of(folder);

        ShardCaptures.Captured(folder, capture.Strategy, Directory.Exists);

        if (capture.Here)
        {
            capture.Project.WriteTo(_captures.Temp);
        }

        var tests = _captures.Tests(capture);
        var listing = await capture.Strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var sources = new SourceFiles(tests.Files, tests.Start);
        var reported = new List<ReportedTest>();

        Assert.Equal(capture.Project.Units, listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));

        // Every question of the strategy's was answered as its runner answers it: one that was not would say so here. Dart's says what each run of its writes.
        Assert.Equal(capture.Strategy is DartRunnerShards dart ? $"each run of {dart.Runner} writes the one file that every other's compiler starts from" : null, listing.OneAtATime);
        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(_captures.Text(folder, capture.Report))), reported.Add));
        Assert.Equal(capture.Project.Reports, reported.Where(test => !test.Loaded).Select(test => test.Joined).Order(StringComparer.Ordinal));

        var names = listing.Units.SelectMany(unit => unit.Names).Concat(listing.Needed).ToHashSet(StringComparer.Ordinal);

        // A test that was listed by none of them is told as none here.
        Assert.Equal(
            names.Order(StringComparer.Ordinal),
            reported.Select(test => capture.Strategy.ListedAs(test.Source is { } source ? test with { Source = sources.Name(source) } : test).FirstOrDefault(names.Contains) ?? "none")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>What a GoogleTest program prints as it lists its tests, where it writes no XML, holds the same ones.</summary>
    [Fact]
    public async Task A_list_GoogleTest_prints_holds_the_same_tests()
    {
        var capture = _captures.Of("googletest");

        ShardCaptures.Captured("googletest", capture.Strategy, Directory.Exists);

        var printed = capture with { Answer = (_, _) => new ShardAnswer(0, ShardFixtures.Text("googletest", "printed.txt"), string.Empty) };
        var listing = await capture.Strategy.ListAsync(_captures.Tests(printed), TestContext.Current.CancellationToken);

        Assert.Equal(capture.Project.Units, listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A Catch2 program that lists a test named across two lines is refused as it is listed, naming that test, and no test of
    /// it is run: no line of the file a shard's tests are given in can choose it. The listing it wrote and printed is the real
    /// program's, whose every test it names, and its report of its whole run names each of them once.
    /// </summary>
    [Fact]
    public async Task A_Catch2_program_that_lists_a_name_of_two_lines_is_refused_naming_it()
    {
        var capture = _captures.Of("catch2");

        ShardCaptures.Captured("catch2", capture.Strategy, Directory.Exists);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => capture.Strategy.ListAsync(_captures.Tests(capture), TestContext.Current.CancellationToken));
        var reported = new List<ReportedTest>();

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "Catch2 lists 'over\ntwo lines', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' "
                + "or is of several lines. Give it another name. No test was run."),
            (refused.ExitCode, refused.Message));

        // The listing is read here as the XML it is, for its strategy reads no further than the name it refuses.
        Assert.Equal(
            capture.Project.Units,
            XDocument.Parse(_captures.Text("catch2", "list.xml")).Descendants("Name").Select(name => name.Value).Order(StringComparer.Ordinal));
        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(_captures.Text("catch2", capture.Report))), reported.Add));
        Assert.Equal(capture.Project.Reports, reported.Select(test => test.Full).Order(StringComparer.Ordinal));
    }
}
