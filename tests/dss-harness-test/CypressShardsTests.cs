using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How Cypress's spec files are found by their names and given, from its documentation alone: nothing of Cypress was
/// measured (it is not downloaded), and these tests hold the strategy to what it says it does with that.
/// </summary>
public sealed class CypressShardsTests : IDisposable, IListsItsFixture<CypressShards>
{
    private readonly TempDirectory _temp = new();

    private readonly CypressShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>Cypress's runner is known by how it is started, whatever its command: one that is not <c>run</c> is refused, naming why.</summary>
    [Theory]
    [InlineData("cypress|run", true)]
    [InlineData("cypress|--headed", true)]
    [InlineData("npx|cypress|run", true)]
    [InlineData("cypress|open", true)]
    [InlineData("cypress", true)]
    [InlineData("jest", false)]
    public void It_is_known_by_how_it_is_started(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// The spec files are those under the configuration's pattern where it writes it as text - <c>**</c> any depth, <c>{a,b}</c>
    /// one of the two - and the documented default's where there is no configuration; never below <c>node_modules</c>.
    /// </summary>
    [Fact]
    public async Task The_spec_files_are_found_by_the_configurations_pattern_or_the_default()
    {
        foreach (var file in (string[])["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.tsx", "cypress/e2e/c.js", "cypress/fixtures/d.cy.js", "node_modules/p/e.cy.js", "src/f.cy.js"])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var asked = new Answers((_, _) => throw new InvalidOperationException("Nothing is asked."));
        var byDefault = await _strategy.ListAsync(Tests("cypress|run", asked), TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.tsx"], byDefault.Units.Select(unit => unit.Source));

        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: { specPattern: ['src/**/*.cy.js', 'cypress/fixtures/*.cy.js'], excludeSpecPattern: 'cypress/fixtures/d.cy.js' } };\n");
        var configured = await _strategy.ListAsync(Tests("cypress|run", asked), TestContext.Current.CancellationToken);

        Assert.Equal(["src/f.cy.js"], configured.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A configuration that computes its pattern, and a command that names its own spec files, its own configuration, what
    /// Cypress's service does with them, or a command of Cypress's that is not <c>run</c>, is refused before anything is built.
    /// </summary>
    [Fact]
    public void What_cypress_would_do_otherwise_is_refused()
    {
        Assert.Equal("its args give '--spec', with which it chooses its spec files again in each shard", _strategy.Problem(Tests("cypress|run|--spec|cypress/e2e/a.cy.js")));
        Assert.Equal("its args give '--parallel', with which Cypress's service splits the spec files itself", _strategy.Problem(Tests("cypress|run|--parallel")));
        Assert.Equal("its args give '--reporter', with which it names a reporter of its own, and each shard is given the one that writes its report", _strategy.Problem(Tests("cypress|run|--reporter|junit")));
        Assert.Equal("its args have cypress run 'open', and not its specs alone: give 'run'", _strategy.Problem(Tests("cypress|open")));
        Assert.Equal("its args give cypress no command, and it runs its specs given 'run' alone", _strategy.Problem(Tests("cypress|--quiet")));
        Assert.Null(_strategy.Problem(Tests("cypress|run|--browser|electron|--quiet")));

        _temp.WriteFile("cypress.config.js", "const root = process.cwd();\nmodule.exports = { e2e: { specPattern: root + '/**/*.cy.js' } };\n");

        Assert.Equal(
            "'cypress.config.js' writes its specPattern in a way that cannot be read as text, and the spec files are found by it: write the pattern as a string or an array of strings",
            _strategy.Problem(Tests("cypress|run")));
    }

    /// <summary>
    /// Each spec file is given a run of its own, with the JSON of Mocha's reporter written below its results: a run's report
    /// is of the one spec it was given, whatever it names of files.
    /// </summary>
    [Fact]
    public void Each_spec_file_runs_in_a_run_of_its_own()
    {
        var tests = Tests("cypress|run|--browser|electron");
        var runs = _strategy.Give(tests, new TestListing([]), [Unit("cypress/e2e/a.cy.js"), Unit("cypress/e2e/sub/b.cy.tsx")], Shards.Next(tests));

        Assert.Equal(
            [
                $"cypress run --browser electron --spec cypress/e2e/a.cy.js --reporter json --reporter-options output={Path.Combine(runs[0].Results, CypressShards.ReportName)}",
                $"cypress run --browser electron --spec cypress/e2e/sub/b.cy.tsx --reporter json --reporter-options output={Path.Combine(runs[1].Results, CypressShards.ReportName)}",
            ],
            runs.Select(run => Line(run.Command)));
        Assert.Equal(runs.Select(run => Path.Combine(run.Results, CypressShards.ReportName)), runs.Select(run => run.Report));
        Assert.NotEqual(runs[0].Results, runs[1].Results);
    }

    /// <summary>A test was listed as the spec file that holds it, where its report names one.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
        => Assert.Equal(["cypress/e2e/a.cy.js"], _strategy.ListedAs(new ReportedTest("adds", null, 0.1) { Source = "cypress/e2e/a.cy.js" }));

    /// <summary>A graph test is held by the unit of its file, whatever its tests; a file the listing does not hold holds nothing.</summary>
    [Fact]
    public async Task A_graph_test_is_held_by_the_unit_of_its_file()
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        var listing = await _strategy.ListAsync(Tests("cypress|run", new Answers((_, _) => throw new InvalidOperationException("Nothing is asked."))), TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js"], Named(_strategy.Holding(listing, GraphTests.In("cypress/e2e/a.cy.js"))));
        Assert.Empty(_strategy.Holding(listing, GraphTests.In("cypress/e2e/b.cy.js")));
    }

    /// <inheritdoc/>
    /// <remarks>The fixture's spec files are found by its configuration's pattern; Cypress itself is never asked, nor run.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
    {
        AffectedProjects.CopyTo(AffectedProjects.Folder(nameof(CypressShards)), _temp);

        return _strategy.ListAsync(Tests("cypress|run"), cancellationToken);
    }

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(CypressShards));

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
