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
    [InlineData("cypress|run|--component", true)]
    [InlineData("cypress|--headed", true)]
    [InlineData("npx|cypress|run", true)]
    [InlineData("cypress|open", true)]
    [InlineData("cypress", true)]
    [InlineData("jest", false)]
    public void It_is_known_by_how_it_is_started(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// The spec files are those under the pattern the configuration's e2e block writes as text - <c>**</c> any depth,
    /// <c>{a,b}</c> one of the two - less those its excluding pattern names, and the documented default's where the block
    /// names none; never below <c>node_modules</c>. What a comment says, the component testing type's block and a key of
    /// that name elsewhere are none of it.
    /// </summary>
    [Fact]
    public async Task The_spec_files_are_found_by_the_e2e_blocks_pattern_or_the_default()
    {
        foreach (var file in (string[])["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.tsx", "cypress/e2e/c.js", "cypress/fixtures/d.cy.js", "node_modules/p/e.cy.js", "src/f.cy.js", "src/g.cy.ts"])
        {
            _temp.WriteFile(file, string.Empty);
        }

        _temp.WriteFile(
            "cypress.config.ts",
            "import { defineConfig } from 'cypress';\n\n"
            + "export default defineConfig({\n"
            + "  env: { e2e: 'staging', specPattern: 'src/**/*.cy.ts' },\n"
            + "  // e2e: { specPattern: 'src/**/*.cy.ts' },\n"
            + "  component: { specPattern: 'src/**/*.cy.ts' },\n"
            + "  e2e: {\n"
            + "    baseUrl: 'http://localhost:3000',\n"
            + "    setupNodeEvents(on, config) { return { ...config, specPattern: 'src/**/*.cy.ts' }; },\n"
            + "    /* specPattern: 'src/**', */\n"
            + "  },\n"
            + "});\n");

        var byDefault = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.tsx"], byDefault.Units.Select(unit => unit.Source));

        _temp.WriteFile(
            "cypress.config.ts",
            "module.exports = { e2e: { specPattern: ['src/**/*.cy.js', \"cypress/fixtures/*.cy.js\",], excludeSpecPattern: 'cypress/fixtures/d.cy.js' } };\n");
        var configured = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["src/f.cy.js"], configured.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A command that names its own spec files - by its option's letter too - its own configuration or project, its
    /// component specs, what Cypress's service does with them, or a command of Cypress's that is not <c>run</c>, is refused
    /// before anything is built.
    /// </summary>
    [Fact]
    public void What_cypress_would_do_otherwise_is_refused()
    {
        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: {} };\n");

        Assert.Equal("its args give '--spec', with which it chooses its spec files again in each shard", _strategy.Problem(Tests("cypress|run|--spec|cypress/e2e/a.cy.js")));
        Assert.Equal("its args give '--spec', with which it chooses its spec files again in each shard", _strategy.Problem(Tests("cypress|run|-s|cypress/e2e/a.cy.js")));
        Assert.Equal("its args give '--parallel', with which Cypress's service splits the spec files itself", _strategy.Problem(Tests("cypress|run|--parallel")));
        Assert.Equal("its args give '--reporter', with which it names a reporter of its own, and each shard is given the one that writes its report", _strategy.Problem(Tests("cypress|run|--reporter|junit")));
        Assert.Equal(
            "its args give '--project', with which it reads its project, and finds its spec files, in another directory than its tests start in: start them there",
            _strategy.Problem(Tests("cypress|run|-P|web")));
        Assert.Equal("its args give '--component', with which it runs its component specs, and only its end-to-end specs are found here", _strategy.Problem(Tests("cypress|run|--component")));
        Assert.Equal("its args have cypress run 'open', and not its specs alone: give 'run'", _strategy.Problem(Tests("cypress|open")));
        Assert.Equal("its args give cypress no command, and it runs its specs given 'run' alone", _strategy.Problem(Tests("cypress|--quiet")));
        Assert.Null(_strategy.Problem(Tests("cypress|run|--browser|electron|--quiet|--e2e")));
    }

    /// <summary>
    /// A configuration whose spec files' patterns cannot be read as the text it writes - computed, spread into its e2e block,
    /// its block computed or written twice, a pattern of what Cypress reads as more than a character - one that exports no
    /// object written out whole - another file's, a call's, one spread from another or with a key computed, none, two - and no
    /// configuration at all, are refused before anything is built, and the listing would refuse them too: none is read as
    /// one that names no pattern, whose default would leave out the spec files the whole run runs.
    /// </summary>
    [Theory]
    [InlineData(
        "const root = process.cwd();\nmodule.exports = { e2e: { specPattern: root + '/**/*.cy.js' } };\n",
        "'cypress.config.js' computes its specPattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: [base, 'a.cy.js'] } };\n",
        "'cypress.config.js' computes its excludeSpecPattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: { specPattern: `${dir}/*.cy.js` } };\n",
        "'cypress.config.js' computes its specPattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: { ...shared, baseUrl: 'http://localhost' } };\n",
        "'cypress.config.js' spreads another object into its e2e block, which may give its spec files' pattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: shared.e2e };\n",
        "'cypress.config.js' computes its e2e block, where its spec files' pattern is, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: {}, 'e2e': {} };\n",
        "'cypress.config.js' writes its e2e block more than once, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: { specPattern: ['cypress/e2e/*.cy.js', 'cypress/legacy/*.spec.[jt]s'] } };\n",
        "'cypress.config.js' writes the pattern 'cypress/legacy/*.spec.[jt]s', whose '[', ']' Cypress reads as more than a character, and the spec files are found here by '*', '**', '?' and '{a,b}' alone: write it with those")]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: '!(a).cy.js' } };\n",
        "'cypress.config.js' writes the pattern '!(a).cy.js', whose '(', ')', '!' Cypress reads as more than a character, and the spec files are found here by '*', '**', '?' and '{a,b}' alone: write it with those")]
    [InlineData(
        "module.exports = { e2e: { ['specPattern']: 'src/**/*.cy.js' } };\n",
        "'cypress.config.js' computes a key of its e2e block, which may be its spec files' pattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e: { get specPattern() { return 'src/**/*.cy.js'; } } };\n",
        "'cypress.config.js' computes its specPattern, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = { e2e() { return { specPattern: 'src/**/*.cy.js' }; } };\n",
        "'cypress.config.js' computes its e2e block, where its spec files' pattern is, and the spec files are found by it: write it as a string or an array of strings in its e2e block")]
    [InlineData(
        "module.exports = require('./cypress.base.js');\n",
        "'cypress.config.js' exports what it computes, not an object written out whole, " + ExportIt)]
    [InlineData(
        "const { defineConfig } = require('cypress');\nconst base = require('./cypress.base.js');\nmodule.exports = defineConfig(base);\n",
        "'cypress.config.js' exports what it computes, not an object written out whole, " + ExportIt)]
    [InlineData(
        "module.exports = defineConfig({ video: false }).with(base);\n",
        "'cypress.config.js' exports what it computes, not an object written out whole, " + ExportIt)]
    [InlineData(
        "module.exports.e2e = { specPattern: 'src/**/*.cy.js' };\n",
        "'cypress.config.js' exports what it computes, not an object written out whole, " + ExportIt)]
    [InlineData(
        "import base from './cypress.base.js';\nexport default defineConfig({ ...base, video: false });\n",
        "'cypress.config.js' spreads another object into the object it exports, which may give it an e2e block, " + ExportIt)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' }, ...base };\n",
        "'cypress.config.js' spreads another object into the object it exports, which may give it an e2e block, " + ExportIt)]
    [InlineData(
        "module.exports = { [name]: { specPattern: 'src/**/*.cy.js' } };\n",
        "'cypress.config.js' computes a key of the object it exports, which may be an e2e block, " + ExportIt)]
    [InlineData(
        "const config = { e2e: { specPattern: 'src/**/*.cy.js' } };\n",
        "'cypress.config.js' exports no configuration, " + ExportIt)]
    [InlineData(
        "module.exports = { video: false };\nmodule.exports = { e2e: { specPattern: 'src/**/*.cy.js' } };\n",
        "'cypress.config.js' exports its configuration more than once, " + ExportIt)]
    [InlineData(
        null,
        "no configuration file of Cypress's (cypress.config.js, cypress.config.mjs, cypress.config.cjs, cypress.config.ts) is where its tests start, and Cypress runs none without one")]
    public async Task A_configuration_whose_patterns_cannot_be_read_is_refused(string? configuration, string refused)
    {
        if (configuration is not null)
        {
            _temp.WriteFile("cypress.config.js", configuration);
        }

        Assert.Equal(refused, _strategy.Problem(Tests("cypress|run")));

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {refused}. No test was run.", listed.Message);
    }

    /// <summary>
    /// The object a configuration exports is read where it is written out whole however it is exported: by <c>export =</c>,
    /// given to <c>defineConfig</c> through the module that holds it with a comma after it, or with a type said of it.
    /// </summary>
    [Theory]
    [InlineData("export = { e2e: { specPattern: 'src/*.cy.js' } };\n")]
    [InlineData("const cypress = require('cypress');\nmodule.exports = cypress.defineConfig({ e2e: { specPattern: 'src/*.cy.js' } },);\n")]
    [InlineData("import { defineConfig } from 'cypress';\nexport default defineConfig({ e2e: { specPattern: 'src/*.cy.js' } } as Configuration)\nconst unused = 1;\n")]
    public async Task An_object_written_out_whole_is_read_however_it_is_exported(string configuration)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("src/f.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", configuration);

        var listing = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["src/f.cy.js"], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// Each spec file is given a run of its own, with the JUnit report of the <c>junit</c> reporter written below its results
    /// as the documentation shows (<c>mochaFile=</c>): a run's report is of the one spec it was given, which it says.
    /// </summary>
    [Fact]
    public void Each_spec_file_runs_in_a_run_of_its_own()
    {
        var tests = Tests("cypress|run|--browser|electron");
        var runs = _strategy.Give(tests, new TestListing([]), [Unit("cypress/e2e/a.cy.js"), Unit("cypress/e2e/sub/b.cy.tsx")], Shards.Next(tests));

        Assert.Equal(
            [
                $"cypress run --browser electron --spec cypress/e2e/a.cy.js --reporter junit --reporter-options mochaFile={Path.Combine(runs[0].Results, CypressShards.ReportName)}",
                $"cypress run --browser electron --spec cypress/e2e/sub/b.cy.tsx --reporter junit --reporter-options mochaFile={Path.Combine(runs[1].Results, CypressShards.ReportName)}",
            ],
            runs.Select(run => Line(run.Command)));
        Assert.Equal(runs.Select(run => Path.Combine(run.Results, CypressShards.ReportName)), runs.Select(run => run.Report));
        Assert.Equal(["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.tsx"], runs.Select(run => run.Source));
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
        _temp.WriteFile("cypress.config.mjs", "export default { e2e: { specPattern: 'cypress/e2e/*.cy.js' } };\n");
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

    /// <summary>What follows a reason the object a configuration exports is not read.</summary>
    private const string ExportIt = "and the e2e block that gives its spec files' pattern is read here from an object written out whole alone: "
        + "export the object itself, or give it alone to defineConfig, as Cypress's documentation does";

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
