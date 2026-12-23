using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How Cypress's spec files are found by their names and given, from its documentation and its source alone: nothing of Cypress was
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
    /// names none; below <c>node_modules</c> only where a pattern names it. What a comment says, the component testing type's block, a key of that
    /// name elsewhere and a <c>setupNodeEvents</c> hook that returns nothing and only reads its config are none of it.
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
            + "    setupNodeEvents(on, config) {\n"
            + "      // implement node event listeners here\n"
            + "      on('task', { log(message) { console.log(message); return null; } });\n"
            + "      if (config.isTextTerminal) { return; }\n"
            + "    },\n"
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
    /// one that names no pattern, whose default would leave out the spec files the whole run runs. An extglob as '*(a)' is
    /// among them, which picomatch 2.3.2 reads otherwise than 2.3.1, either of which Cypress's lock may hold; braces
    /// anywhere but in a pattern's last name after a glob there, or in one that holds '**' as written or expanded, where
    /// whether fast-glob expands them before it parts a pattern's choices into walks and looks for some as files, or walks
    /// and matches them as they stand, was not read; and additionalIgnorePattern written at the top level or in the block,
    /// by which Cypress's search leaves spec files out as its run mode, not read, gives it.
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
        "module.exports = { e2e: { specPattern: 'cypress/e2e/*(a).cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/*(a).cy.js', whose '(', ')' Cypress reads as more than a character, and the spec files are found here by '*', '**', '?' and '{a,b}' alone: write it with those")]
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
        "module.exports = { e2e: { specPattern: 'cypress/e2e/{a}.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{a}.cy.js', whose braces are not each a choice parted by ',' that holds no quote" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: 'cypress/e2e/{1..3}.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{1..3}.cy.js', whose braces are not each a choice parted by ',' that holds no quote" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/{a,b.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{a,b.cy.js', whose braces are not each a choice parted by ',' that holds no quote" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { specPattern: \"cypress/e2e/{a,'b'}.cy.js\" } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{a,'b'}.cy.js', whose braces are not each a choice parted by ',' that holds no quote" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/{sub/,{skip,nothing}/,}*.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{sub/,{skip,nothing}/,}*.cy.js', " + BracesElsewhere)]
    [InlineData(
        "module.exports = { e2e: { specPattern: '{**/x.cy.js,cypress/e2e/*.cy.js}' } };\n",
        "'cypress.config.js' writes the pattern '{**/x.cy.js,cypress/e2e/*.cy.js}', " + BracesElsewhere)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/{a,b}.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{a,b}.cy.js', " + BracesElsewhere)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/{.,}*.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{.,}*.cy.js', " + BracesElsewhere)]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: 'cypress/e2e/{sub,skip}' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/{sub,skip}', " + BracesElsewhere)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/**{.cy.js,.cy.ts}' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/**{.cy.js,.cy.ts}', " + BracesGlobstar)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress/e2e/*{a,**}' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/*{a,**}', " + BracesGlobstar)]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: 'cypress/e2e/*{*,.skip.js}' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/*{*,.skip.js}', " + BracesGlobstar)]
    [InlineData(
        "module.exports = { additionalIgnorePattern: ['cypress/e2e/wip/**'], e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n",
        "'cypress.config.js' writes additionalIgnorePattern, " + IgnoredBy)]
    [InlineData(
        "module.exports = defineConfig({ e2e: { get additionalIgnorePattern() { return 'cypress/e2e/wip/**'; } } });\n",
        "'cypress.config.js' writes additionalIgnorePattern in its e2e block, " + IgnoredBy)]
    [InlineData(
        "module.exports = { e2e: { specPattern: 'cypress\\\\e2e\\\\*.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress\\e2e\\*.cy.js', whose '\\' Cypress reads as more than a character" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { specPattern: ['cypress/e2e/a|b.cy.js'] } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/a|b.cy.js', whose '|' Cypress reads as more than a character" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: 'cypress/e2e/\"a\".cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/e2e/\"a\".cy.js', whose '\"' Cypress reads as more than a character" + WriteWithThose)]
    [InlineData(
        "module.exports = { e2e: { specPattern: '/cypress/e2e/*.cy.js' } };\n",
        "'cypress.config.js' writes the pattern '/cypress/e2e/*.cy.js', whose path begins at the root of the file system, and the spec files are found here by their paths from where the tests start: write it so")]
    [InlineData(
        "module.exports = { e2e: { excludeSpecPattern: 'cypress/../cypress/e2e/*.cy.js' } };\n",
        "'cypress.config.js' writes the pattern 'cypress/../cypress/e2e/*.cy.js', whose '..' names a directory by where it stands, and the spec files are found here by their paths from where the tests start: write it without")]
    [InlineData(
        null,
        "no configuration file of Cypress's (cypress.config.ts, cypress.config.mjs, cypress.config.cjs, cypress.config.js, cypress.config.mts, cypress.config.cts) is where its tests start, and Cypress runs none without one")]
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
    /// The spec files are found as Cypress's search finds them, read from its source: no <c>*</c>, <c>?</c> or <c>**</c> is
    /// the first '.' of a name the pattern does not write, and an excluding pattern leaves such a name out too; <c>**</c> with
    /// anything else in its part is one <c>*</c>; a leading <c>./</c> and slashes run together are passed over; a directory
    /// named is every file below it, as an excluding pattern's is, its <c>..</c> taken with the part before it; braces in the
    /// last name after a glob there are choices, nested and empty ones too; an excluding pattern whose last part names one
    /// name leaves out every directory it matches below where its walk starts; <c>node_modules</c> is left out unless a
    /// pattern names it, and <c>*.hot-update.js</c> where the block leaves out nothing of its own; a pattern without a glob
    /// is a file looked for; and one whose directories before its first glob hold a <c>?</c> that is no glob there is walked
    /// from a directory of that name.
    /// </summary>
    [Theory]
    [InlineData(null, null, "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js")]
    [InlineData("'**/*.cy.js'", null, "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js|n.cy.js")]
    [InlineData("['cypress/e2e/.*/*.cy.js', '**/.*.cy.js']", null, "cypress/e2e/.b.cy.js|cypress/e2e/.c/d.cy.js")]
    [InlineData("['cypress/e2e/?b.cy.js', 'cypress/e2e/?.cy.js']", null, "cypress/e2e/a.cy.js")]
    [InlineData("'cypress/e2e**/*.cy.js'", null, "cypress/e2e/a.cy.js")]
    [InlineData("'./cypress//e2e/sub/*.cy.js'", null, "cypress/e2e/sub/e.cy.js")]
    [InlineData("'cypress/*//*.cy.js'", null, "cypress/e2e/a.cy.js")]
    [InlineData("'cypress/e2e/sub'", null, "cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js")]
    [InlineData("'cypress/e2e/sub/../skip'", null, "cypress/e2e/skip/f.cy.js")]
    [InlineData("'cypress/e2e/*{.x,{y.,z}}*s'", null, "cypress/e2e/a.cy.js")]
    [InlineData("'cypress/e2e/?{.cy,}.js'", null, "cypress/e2e/a.cy.js")]
    [InlineData("'cypress/e2e/.*.cy.js'", "'**/*b.cy.js'", "")]
    [InlineData("'**/*.cy.js'", "'**/skip'", "cypress/e2e/a.cy.js|cypress/e2e/sub/e.cy.js|n.cy.js")]
    [InlineData("'**/*.cy.js'", "'cypress/e2e/sub'", "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|n.cy.js")]
    [InlineData("'**/*.cy.js'", "'**/e2e'", "n.cy.js")]
    [InlineData("'cypress/e2e/*.cy.js'", "'**/e2e'", "cypress/e2e/a.cy.js")]
    [InlineData("'cypress/e2e/**/*.cy.js'", "'**/e2e'", "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js")]
    [InlineData("'node_modules/**/*.cy.js'", null, "node_modules/h/i.cy.js")]
    [InlineData("'**/*.js'", null, "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js|cypress/j.hot-update.js|n.cy.js")]
    [InlineData("'**/*.js'", "[]", "cypress/e2e/a.cy.js|cypress/e2e/skip/f.cy.js|cypress/e2e/sub/e.cy.js|cypress/e2e/sub/skip/g.cy.js|cypress/j.hot-update.js|k.hot-update.js|n.cy.js")]
    [InlineData("['n.cy.js', 'none.cy.js']", null, "n.cy.js")]
    [InlineData("'cypress/e?e/*.cy.js'", null, "")]
    [InlineData("'cypress/*2e/*.cy.js'", null, "cypress/e2e/a.cy.js")]
    public async Task The_spec_files_are_found_as_cypresss_search_finds_them(string? specPattern, string? excludeSpecPattern, string found)
    {
        foreach (var file in (string[])["cypress/e2e/a.cy.js", "cypress/e2e/.b.cy.js", "cypress/e2e/.c/d.cy.js", "cypress/e2e/sub/e.cy.js", "cypress/e2e/skip/f.cy.js", "cypress/e2e/sub/skip/g.cy.js", "node_modules/h/i.cy.js", "cypress/j.hot-update.js", "k.hot-update.js", ".l/m.cy.js", "n.cy.js"])
        {
            _temp.WriteFile(file, string.Empty);
        }

        var block = new List<string>();

        if (specPattern is not null)
        {
            block.Add($"specPattern: {specPattern}");
        }

        if (excludeSpecPattern is not null)
        {
            block.Add($"excludeSpecPattern: {excludeSpecPattern}");
        }

        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ {string.Join(", ", block)} }} }};\n");

        Assert.Null(_strategy.Problem(Tests("cypress|run")));

        var listing = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal([.. found.Split('|', StringSplitOptions.RemoveEmptyEntries)], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A link to a directory is walked into as fast-glob follows one by its default, as far as its deep filter takes the walk:
    /// a link back into the walk is followed round as deep as the pattern's parts reach, where none says every depth, and one
    /// an excluding pattern leaves out is not followed, as a directory it leaves out is not walked. Each pattern written is
    /// walked by a deep filter of its own, as globby gives fast-glob a call for each: one that takes every depth below its
    /// first section never takes a directory for another that reaches the link back.
    /// </summary>
    [Theory]
    [InlineData("['cypress/e2e/*/*/*.cy.js', 'cypress/e2e/z*/**/*.cy.js']", null, "cypress/e2e/sub/loop/a.cy.js")]
    [InlineData("'cypress/e2e/*/*.cy.js'", null, "cypress/e2e/linked/c.cy.js|cypress/e2e/sub/b.cy.js")]
    [InlineData("'cypress/e2e/*/*/*.cy.js'", null, "cypress/e2e/sub/loop/a.cy.js")]
    [InlineData("'cypress/e2e/linked/*.cy.js'", null, "cypress/e2e/linked/c.cy.js")]
    [InlineData(null, "'**/sub/**'", "cypress/e2e/a.cy.js|cypress/e2e/linked/c.cy.js")]
    [InlineData(null, "'**/loop/**'", "cypress/e2e/a.cy.js|cypress/e2e/linked/c.cy.js|cypress/e2e/sub/b.cy.js")]
    public async Task A_link_to_a_directory_is_followed_as_cypresss_search_follows_it(string? specPattern, string? excludeSpecPattern, string found)
    {
        Linked(specPattern, excludeSpecPattern);

        var listing = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal([.. found.Split('|')], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// What fails Cypress's search is refused, naming why: a link back into its walk where it looks at every depth, which it
    /// follows round until the system stops it, and a pattern below a file, which dir-glob's look of the pattern as it
    /// stands fails outside Windows before any walk from the file, as a file looked for below one fails.
    /// </summary>
    [Theory]
    [InlineData(null, "the link 'cypress/e2e/sub/loop' leads back into a directory its search walks through, below which it looks at every depth, and it follows the link round until the system stops it")]
    [InlineData("'cypress/e2e.js/*.cy.js'", "its search looks for 'cypress/e2e.js/*.cy.js' below the file 'cypress/e2e.js', and fails there")]
    [InlineData("'cypress/e2e.js/a.cy.js'", "its search looks for 'cypress/e2e.js/a.cy.js' below the file 'cypress/e2e.js', and fails there")]
    public async Task What_fails_cypresss_search_is_refused(string? specPattern, string why)
    {
        Linked(specPattern, null);

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {why}. No test was run.", listed.Message);
    }

    /// <summary>
    /// A link to a file is listed as the file, as fast-glob lists one; one that leads nowhere, round to itself or below a file
    /// is passed over where a walk meets it, as fast-glob keeps it as the link it is, no file, and a path looked for below one
    /// that leads nowhere is not there. On a Windows leg a look below a file, or through a link that leads below one or round
    /// to itself on the way, finds nothing, as Node's there does.
    /// </summary>
    [Theory]
    [InlineData("'cypress/e2e/*.cy.js'", false, "cypress/e2e/a.cy.js|cypress/e2e/b.cy.js")]
    [InlineData("'cypress/e2e/*.cy.js'", true, "cypress/e2e/a.cy.js|cypress/e2e/b.cy.js")]
    [InlineData("['cypress/e2e/b.cy.js', 'cypress/e2e/gone.cy.js', 'cypress/e2e/gone.cy.js/a.cy.js']", false, "cypress/e2e/b.cy.js")]
    [InlineData("['cypress/e2e/b.cy.js', 'cypress/e2e/below.cy.js', 'cypress/e2e/b.cy.js/a.cy.js', 'cypress/e2e/round.cy.js/a.cy.js']", true, "cypress/e2e/b.cy.js")]
    [InlineData("['cypress/e2e/b.cy.js', 'cypress/e2e/below.cy.js/*.cy.js', 'cypress/e2e/b.cy.js/sub/*.cy.js']", true, "cypress/e2e/b.cy.js")]
    public async Task A_link_to_a_file_is_listed_as_cypresss_search_lists_it(string specPattern, bool windows, string found)
    {
        FileLinked(specPattern);

        var listing = await _strategy.ListAsync(Tests("cypress|run") with { Platform = windows ? PlatformNames.Windows : PlatformNames.Linux }, TestContext.Current.CancellationToken);

        Assert.Equal([.. found.Split('|')], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A link Cypress's search looks for or walks from that leads round to itself fails the search, and outside Windows one
    /// that leads below a file, or round to itself on the way, does too, as a walk from a link to a file does on Windows,
    /// where dir-glob's look of the pattern below it finds nothing, and outside Windows that look, below the file; each is
    /// refused naming why.
    /// </summary>
    [Theory]
    [InlineData("'cypress/e2e/round.cy.js'", false, "the link 'cypress/e2e/round.cy.js' leads round to itself, and its search fails there")]
    [InlineData("'cypress/e2e/round.cy.js'", true, "the link 'cypress/e2e/round.cy.js' leads round to itself, and its search fails there")]
    [InlineData("'cypress/e2e/round.cy.js/*.cy.js'", true, "the link 'cypress/e2e/round.cy.js' leads round to itself, and its search fails there")]
    [InlineData("'cypress/e2e/round.cy.js/a.cy.js'", false, "the link 'cypress/e2e/round.cy.js' leads round to itself, and its search fails there")]
    [InlineData("'cypress/e2e/below.cy.js'", false, "the link 'cypress/e2e/below.cy.js' leads below a file, and its search fails there")]
    [InlineData("'cypress/e2e/b.cy.js/*.cy.js'", false, "its search looks for 'cypress/e2e/b.cy.js/*.cy.js' below the file 'cypress/e2e/b.cy.js', and fails there")]
    [InlineData("'cypress/e2e/b.cy.js/*.cy.js'", true, "its search walks the file 'cypress/e2e/b.cy.js' as a directory, and fails there")]
    [InlineData("'cypress/e2e/b.cy.js/sub/*.cy.js'", false, "its search looks for 'cypress/e2e/b.cy.js/sub/*.cy.js' below the file 'cypress/e2e/b.cy.js', and fails there")]
    public async Task What_fails_cypresss_search_at_a_link_is_refused(string specPattern, bool windows, string why)
    {
        FileLinked(specPattern);

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("cypress|run") with { Platform = windows ? PlatformNames.Windows : PlatformNames.Linux }, TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {why}. No test was run.", listed.Message);
    }

    /// <summary>
    /// What Cypress's search would read that cannot be read here refuses the search naming it, on either leg: a directory it
    /// walks into, whose reading fails fast-glob's search, a spec file it lists, a path it looks for or the path of an
    /// excluding pattern dir-glob looks at that cannot be looked at here, which is not there to the asks of whether a file
    /// or a directory is, as this machine answers for a path this process may not look at, an entry its directory read gives
    /// that is not there to look at again, and a link whose own kind, asked once the walk of links followed it, is gone
    /// since: where what the leg's system answers it cannot be told. A link on the way past which the walk of links could not
    /// see lets that place through (<c>A_link_the_walk_cannot_see_past_lets_the_place_through_naming_it</c>), and outside
    /// Windows a link it walks past whose following is denied is passed over instead
    /// (<c>A_link_its_walk_meets_whose_following_is_denied_is_passed_over_outside_windows</c>). An entry that is not there
    /// to look at again is refused the same
    /// under a held isolation, as a leg's work runs. So is an entry the walk would only walk into, were it a link to a
    /// directory, that the one ask finds nothing at and this machine hides: hidden is never nothing there - nor one whether
    /// this machine hides cannot be told.
    /// </summary>
    [Theory]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "directory", "cypress/e2e/sub", false, "its search cannot read the directory 'cypress/e2e/sub', and fails there")]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "name", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/a.cy.js'", "name", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "gone", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "gone", "cypress/e2e/a.cy.js", true, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "gone", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told", null, true)]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "gone", "cypress/e2e/a.cy.js", true, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told", null, true)]
    [InlineData(false, "'cypress/e2e/*.cy.js'", "name", "cypress/e2e/sub", false, "what is at 'cypress/e2e/sub' cannot be looked at or followed here, so what Cypress's own search does there cannot be told", "'cypress/e2e/sub'")]
    [InlineData(true, "'cypress/e2e/*.cy.js'", "own", "cypress/e2e/b.cy.js", true, "what is at 'cypress/e2e/b.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "hidden", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "hidden", "cypress/e2e/a.cy.js", true, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "untold", "cypress/e2e/a.cy.js", false, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "untold", "cypress/e2e/a.cy.js", true, "what is at 'cypress/e2e/a.cy.js' cannot be looked at or followed here, so what Cypress's own search does there cannot be told")]
    public async Task What_cannot_be_read_here_is_refused_naming_it(bool files, string specPattern, string what, string place, bool windows, string why, string? excludeSpecPattern = null, bool held = false)
    {
        if (files)
        {
            FileLinked(specPattern);
        }
        else
        {
            Linked(specPattern, excludeSpecPattern);
        }

        var isolated = held ? new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) : null;
        var tests = Tests("cypress|run") with { Files = new Unreadable(what, _temp.Combine(place), isolated), Platform = windows ? PlatformNames.Windows : PlatformNames.Linux };

        using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {why}. No test was run.", listed.Message);
    }

    /// <summary>
    /// A link on the way of Cypress's search past which the walk of links could not see - a directory on the way it is
    /// denied passing, on a Windows leg, or where the search names what is through it - lets that place through as itself,
    /// naming it, to end the command refused (13) by its one owner: never read as a search that fails, nor passed over.
    /// </summary>
    [Theory]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "cypress/e2e/linked", true)]
    [InlineData(true, "'cypress/e2e/*.cy.js'", "cypress/e2e/b.cy.js", true)]
    [InlineData(true, "'cypress/e2e/b.cy.js'", "cypress/e2e/b.cy.js", false)]
    [InlineData(false, "'cypress/e2e/linked/c.cy.js'", "cypress/e2e/linked", false)]
    [InlineData(false, "'cypress/e2e/linked/c.cy.js'", "cypress/e2e/linked", true)]
    public async Task A_link_the_walk_cannot_see_past_lets_the_place_through_naming_it(bool files, string specPattern, string place, bool windows)
    {
        if (files)
        {
            FileLinked(specPattern);
        }
        else
        {
            Linked(specPattern, null);
        }

        var unreadable = new Unreadable("link", _temp.Combine(place));
        var tests = Tests("cypress|run") with { Files = unreadable, Platform = windows ? PlatformNames.Windows : PlatformNames.Linux };

        var untold = await Assert.ThrowsAsync<UntoldPathException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Same(Assert.Single(unreadable.Raised), untold);
        Assert.Equal(HarnessExit.Refused, KnownCauses.Refusal(untold).ExitCode);
    }

    /// <summary>
    /// A link Cypress's search walks past whose following this process is denied on the way is passed over on a leg outside
    /// Windows, a link to a directory and one to a file alike: the walk of links is denied there where the system's stat of
    /// the link is, and fast-glob keeps a link whose stat fails as the link it is. On a Windows leg the place is let through
    /// (<c>A_link_the_walk_cannot_see_past_lets_the_place_through_naming_it</c>): Windows passes a directory the walk cannot
    /// hold where the account bypasses traverse checking, so what the stat finds past it cannot be told.
    /// </summary>
    [Theory]
    [InlineData(true, "'cypress/e2e/*.cy.js'", "cypress/e2e/b.cy.js", "cypress/e2e/a.cy.js")]
    [InlineData(false, "'cypress/e2e/*/*.cy.js'", "cypress/e2e/linked", "cypress/e2e/sub/b.cy.js")]
    public async Task A_link_its_walk_meets_whose_following_is_denied_is_passed_over_outside_windows(bool files, string specPattern, string place, string found)
    {
        if (files)
        {
            FileLinked(specPattern);
        }
        else
        {
            Linked(specPattern, null);
        }

        var tests = Tests("cypress|run") with { Files = new Unreadable("link", _temp.Combine(place)), Platform = PlatformNames.Linux };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal([found], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A link Cypress's search walks past whose bytes of where it leads are no UTF-8, which Linux follows as they are and this
    /// machine's walk of links cannot spell, lets the place through, naming it, to end the command - a link to a directory and
    /// one to a file alike: never passed over as one whose stat fails, as one this process is denied on the way is, which
    /// would leave out what the whole run finds through it. The same under a held
    /// isolation, as a leg's work runs, whose listing takes such a link for a file - it cannot follow it - and which is
    /// asked about where the search would walk into it: never read as a hidden place. Linux alone keeps such a name:
    /// macOS's file system keeps none, where the test is skipped, and on Windows every name is text.
    /// </summary>
    [Theory]
    [InlineData(true, "cypress/e2e/shared", false)]
    [InlineData(false, "cypress/e2e/x.cy.js", false)]
    [InlineData(true, "cypress/e2e/shared", true)]
    [InlineData(false, "cypress/e2e/x.cy.js", true)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_link_walked_past_that_this_machine_cannot_spell_is_refused_naming_it(bool directory, string link, bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n");

        byte[] name = [.. "m"u8.ToArray(), 0xE9, .. (directory ? "dia"u8.ToArray() : "dia.cy.js"u8.ToArray())];
        byte[] odd = [.. Encoding.UTF8.GetBytes(_temp.Path), (byte)'/', .. name];
        byte[] inside = [.. odd, .. "/y.cy.js"u8.ToArray()];

        Assert.SkipUnless(directory ? TestLinks.DirectoryByBytes(odd) : TestLinks.FileByBytes(odd), "This file system keeps no name that is no UTF-8.");

        try
        {
            Assert.True(!directory || TestLinks.FileByBytes(inside));
            Assert.True(TestLinks.ByBytes([.. "../../"u8.ToArray(), .. name], Encoding.UTF8.GetBytes(_temp.Combine(link))));

            var tests = Tests("cypress|run") with { Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) };

            using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

            var untold = await Assert.ThrowsAsync<UntoldPathException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

            Assert.Equal(
                (Path.Combine(LinkPaths.Resolve(_temp.Path), link), "is a link that leads to no place that can be followed", false),
                (untold.Place, untold.Why, untold.Denied));
        }
        finally
        {
            // By their bytes: the runtime's own removal of the tree cannot name them.
            if (directory)
            {
                TestLinks.RemoveByBytes(inside);
                TestLinks.RemoveDirectoryByBytes(odd);
            }
            else
            {
                TestLinks.RemoveByBytes(odd);
            }
        }
    }

    /// <summary>
    /// A spec file Cypress's search lists whose name is no UTF-8, which Linux keeps and this machine reads with each such byte
    /// as U+FFFD - a name it cannot look at again - is refused naming it as read: never passed over as nothing there, which
    /// would leave out of every shard a spec file the whole run lists. The same under a held isolation, as a leg's work
    /// runs, whose listing says such a name by its bytes escaped (<c>m\xE9.cy.js</c>), which is no name to look at either.
    /// Linux alone keeps such a name: macOS's file system keeps none, where the test is skipped, and on Windows every name
    /// is text.
    /// </summary>
    [Theory]
    [InlineData(false, "cypress/e2e/m\uFFFD.cy.js")]
    [InlineData(true, "cypress/e2e/m\\xE9.cy.js")]
    [UnsupportedOSPlatform("windows")]
    public async Task A_spec_file_whose_name_this_machine_cannot_spell_is_refused_naming_it(bool held, string named)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n");

        byte[] odd = [.. Encoding.UTF8.GetBytes(_temp.Combine("cypress/e2e")), (byte)'/', .. "m"u8.ToArray(), 0xE9, .. ".cy.js"u8.ToArray()];

        Assert.SkipUnless(TestLinks.FileByBytes(odd), "This file system keeps no name that is no UTF-8.");

        try
        {
            var tests = Tests("cypress|run") with { Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) };

            using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

            var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

            Assert.Equal($"Cypress's spec files could not be found: what is at '{named}' cannot be looked at or followed here, so what Cypress's own search does there cannot be told. No test was run.", listed.Message);
        }
        finally
        {
            // By its bytes: the runtime's own removal of the tree cannot name it.
            TestLinks.RemoveByBytes(odd);
        }
    }

    /// <summary>
    /// A file among those Cypress's search walks past and does not list, asked about only as the search would walk into it
    /// were it a link to a directory, that the one ask of what is there finds nothing at - gone since its directory was
    /// read, as a name this machine cannot look at again is - is passed over, never refused: fast-glob takes a file's kind
    /// from its directory read and looks at no file it does not list. On either leg, with nothing held and under a held
    /// isolation, as a leg's work runs.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_file_the_search_does_not_list_that_has_nothing_at_it_is_passed_over(bool windows, bool held)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/fixtures/data.json", string.Empty);
        _temp.WriteFile("cypress.config.ts", "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n");

        var isolated = held ? new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) : null;
        var tests = Tests("cypress|run") with
        {
            Files = new Unreadable("gone", _temp.Combine("cypress/e2e/fixtures/data.json"), isolated),
            Platform = windows ? PlatformNames.Windows : PlatformNames.Linux,
        };

        using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

        Assert.Equal(["cypress/e2e/a.cy.js"], (await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A file among those Cypress's search walks past and does not list whose name is no UTF-8, which Linux keeps and this
    /// machine cannot look at again, is passed over, never refused as a spec file so named is: fast-glob takes a file's kind
    /// from its directory read and looks at no file it does not list. The same under a held isolation, as a leg's work runs,
    /// whose listing says such a name by its bytes escaped. Linux alone keeps such a name: macOS's file system keeps none,
    /// where the test is skipped, and on Windows every name is text.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_file_the_search_does_not_list_whose_name_this_machine_cannot_spell_is_passed_over(bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n");
        Directory.CreateDirectory(_temp.Combine("cypress/e2e/fixtures"));

        byte[] odd = [.. Encoding.UTF8.GetBytes(_temp.Combine("cypress/e2e/fixtures")), (byte)'/', .. "caf"u8.ToArray(), 0xE9, .. ".json"u8.ToArray()];

        Assert.SkipUnless(TestLinks.FileByBytes(odd), "This file system keeps no name that is no UTF-8.");

        try
        {
            var tests = Tests("cypress|run") with { Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) };

            using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

            Assert.Equal(["cypress/e2e/a.cy.js"], (await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units.Select(unit => unit.Source));
        }
        finally
        {
            // By its bytes: the runtime's own removal of the tree cannot name it.
            TestLinks.RemoveByBytes(odd);
        }
    }

    /// <summary>
    /// On Windows a name the system takes for another where a path that ends at it is asked for - one that ends in a dot - is
    /// refused naming it where Cypress's search would walk into it, were it a link to a directory, and where it looks for
    /// it: a look here asks of another entry, and Node's, by the whole name, of that one. A file's link so named to a
    /// directory, which a look at the other name finds nothing at, is never passed over. The same with nothing held and
    /// under a held isolation, as a leg's work runs. A symbolic link, which Windows without developer mode does not let this
    /// user make, where the test is skipped; on Linux and macOS every name is as it is spelt.
    /// </summary>
    [Theory]
    [InlineData("'cypress/e2e/**/*.cy.js'", false)]
    [InlineData("'cypress/e2e/**/*.cy.js'", true)]
    [InlineData("'cypress/e2e/x./*.cy.js'", false)]
    [InlineData("'cypress/e2e/x./*.cy.js'", true)]
    public async Task A_name_the_system_takes_for_another_is_refused_naming_it(string specPattern, bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a dot or a space off the end of a name; on Linux and macOS every name is as it is spelt.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("shared/c.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: {specPattern} }} }};\n");

        // By the whole name, which alone keeps the dot at the end of it.
        var named = @"\\?\" + Path.Combine(Path.GetFullPath(_temp.Combine("cypress/e2e")), "x.");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(named, Path.GetFullPath(_temp.Combine("shared"))));

        try
        {
            var tests = Tests("cypress|run") with { Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())), Platform = PlatformNames.Windows };

            using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

            var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

            Assert.Equal("Cypress's spec files could not be found: what is at 'cypress/e2e/x.' cannot be looked at or followed here, so what Cypress's own search does there cannot be told. No test was run.", listed.Message);
        }
        finally
        {
            File.Delete(named);
        }
    }

    /// <summary>
    /// Under a held isolation, as a leg's work runs, what Cypress's search would look at that this machine hides - a hidden
    /// place among the spec files it walks into, a link among them that leads into one, a path it looks for below one - is
    /// refused naming it, never passed over as nothing there: the leg's system meets a denial there on macOS and Windows,
    /// where this machine is told nothing. A hidden place the search never looks at refuses nothing.
    /// </summary>
    [Theory]
    [InlineData("'cypress/e2e/**/*.cy.js'", "cypress/e2e/private")]
    [InlineData("'cypress/e2e/w*/*.cy.js'", "cypress/e2e/way")]
    [InlineData("'cypress/e2e/private/p.cy.js'", "cypress/e2e/private")]
    [InlineData("'cypress/e2e/a*.cy.js'", null)]
    public async Task What_this_machine_hides_where_cypresss_search_looks_is_refused_naming_it(string specPattern, string? place)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/private/p.cy.js", string.Empty);
        _temp.WriteFile("secrets/s.cy.js", string.Empty);
        TestLinks.DirectoryLink(_temp.Combine("cypress/e2e/way"), _temp.Combine("secrets"));
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: {specPattern} }} }};\n");

        var tests = Tests("cypress|run") with { Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) };

        using var isolation = TestIsolation.Hiding(_temp.Combine("cypress/e2e/private"), _temp.Combine("secrets"));

        if (place is null)
        {
            Assert.Equal(["cypress/e2e/a.cy.js"], (await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units.Select(unit => unit.Source));
            return;
        }

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: what is at '{place}' cannot be looked at or followed here, so what Cypress's own search does there cannot be told. No test was run.", listed.Message);
    }

    /// <summary>
    /// On a Windows leg, which keeps a link a file's or a directory's, a link of another kind than what it leads to - a file's
    /// link to a directory, a directory's link to a file - is refused naming it wherever Cypress's search would list it or
    /// walk into it as either: met by a walk, looked for, or the root of a walk; and so is a link that leads through one, or
    /// whose own target is on the way through one, naming the link it leads through: what the stat its search takes of such
    /// a link, or through one, answers there was not read. One the search would neither list nor walk into refuses nothing.
    /// Each the same with nothing held and under a held isolation, as a leg's work runs, where whether a directory is there
    /// follows a link: a link's own kind is the one look at it itself, through the directory held that it is in. Symbolic
    /// links, which Windows without developer mode does not let this user make, where the test is skipped; outside Windows a
    /// link is of no kind of its own.
    /// </summary>
    [Theory]
    [InlineData("'cypress/e2e/**/*.cy.js'", false, "the link 'cypress/e2e/shared' is a file link that leads to a directory")]
    [InlineData("'cypress/e2e/*.cy.js'", false, "the link 'cypress/e2e/x.cy.js' is a directory link that leads to a file")]
    [InlineData("'cypress/e2e/x.cy.js'", false, "the link 'cypress/e2e/x.cy.js' is a directory link that leads to a file")]
    [InlineData("'cypress/e2e/shared/*.cy.js'", false, "the link 'cypress/e2e/shared' is a file link that leads to a directory")]
    [InlineData("'cypress/e2e/chain/*.cy.js'", false, "the link 'cypress/e2e/chain' leads through the link 'mid', a file link that leads to a directory")]
    [InlineData("'cypress/e2e/via/*.cy.js'", false, "the link 'cypress/e2e/via' leads through the link 'mid', a file link that leads to a directory")]
    [InlineData("'cypress/e2e/a*.cy.js'", false, null)]
    [InlineData("'cypress/e2e/**/*.cy.js'", true, "the link 'cypress/e2e/shared' is a file link that leads to a directory")]
    [InlineData("'cypress/e2e/*.cy.js'", true, "the link 'cypress/e2e/x.cy.js' is a directory link that leads to a file")]
    [InlineData("'cypress/e2e/x.cy.js'", true, "the link 'cypress/e2e/x.cy.js' is a directory link that leads to a file")]
    [InlineData("'cypress/e2e/shared/*.cy.js'", true, "the link 'cypress/e2e/shared' is a file link that leads to a directory")]
    [InlineData("'cypress/e2e/chain/*.cy.js'", true, "the link 'cypress/e2e/chain' leads through the link 'mid', a file link that leads to a directory")]
    [InlineData("'cypress/e2e/via/*.cy.js'", true, "the link 'cypress/e2e/via' leads through the link 'mid', a file link that leads to a directory")]
    [InlineData("'cypress/e2e/a*.cy.js'", true, null)]
    public async Task A_link_of_another_kind_than_what_it_leads_to_is_refused_on_a_windows_leg(string specPattern, bool held, string? why)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a link a file's or a directory's.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("shared/c.cy.js", string.Empty);
        _temp.WriteFile("shared/sub/d.cy.js", string.Empty);
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(_temp.Combine("cypress/e2e/shared"), _temp.Combine("shared"));
            Directory.CreateSymbolicLink(_temp.Combine("cypress/e2e/x.cy.js"), _temp.Combine("shared/c.cy.js"));

            // A directory's link to a file's link to a directory, and one whose target is on the way through that.
            File.CreateSymbolicLink(_temp.Combine("mid"), _temp.Combine("shared"));
            Directory.CreateSymbolicLink(_temp.Combine("cypress/e2e/chain"), _temp.Combine("mid"));
            Directory.CreateSymbolicLink(_temp.Combine("cypress/e2e/via"), _temp.Combine("mid/sub"));
        });
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: {specPattern} }} }};\n");

        var tests = Tests("cypress|run") with { Platform = PlatformNames.Windows, Files = new IsolatedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create())) };

        using var isolation = held ? TestIsolation.Hiding(_temp.Combine("hidden")) : null;

        if (why is null)
        {
            Assert.Equal(["cypress/e2e/a.cy.js"], (await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units.Select(unit => unit.Source));
            return;
        }

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {why}, and what Cypress's own search does at such a link on Windows is not read here. No test was run.", listed.Message);
    }

    /// <summary>
    /// A path Cypress's search looks for, or walks from, that this user may not look at - below a directory it may not search -
    /// is refused naming it, never read as one that is not there, as fast-glob's error filter lets a path not there alone
    /// pass; so is a pattern there, of either kind, that dir-glob looks at as it stands, though the walk would list and enter
    /// nothing there; a link its walk meets that leads there is passed over, as fast-glob keeps a link whose stat fails as the
    /// link it is. Linux and macOS, where a directory's mode keeps this user out; one who looks past it, as root does, skips
    /// the test.
    /// </summary>
    [Theory]
    [InlineData("specPattern: ['cypress/e2e/*.cy.js', 'cypress/e2e/kept/p.cy.js']", "cypress/e2e/kept/p.cy.js")]
    [InlineData("specPattern: 'cypress/e2e/kept/deep/*.cy.js'", "cypress/e2e/kept/deep")]
    [InlineData("specPattern: 'cypress/e2e/kept/*.cy.ts'", "cypress/e2e/kept/*.cy.ts")]
    [InlineData("specPattern: 'cypress/e2e/*.cy.js', excludeSpecPattern: 'cypress/e2e/kept/**'", "cypress/e2e/kept/**")]
    [InlineData("specPattern: 'cypress/e2e/*.cy.js'", null)]
    [UnsupportedOSPlatform("windows")]
    public async Task A_path_this_user_may_not_look_at_is_refused_naming_it_where_the_search_looks_for_it(string block, string? place)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A directory's mode keeps this user out on Linux and macOS alone.");

        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/kept/p.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/kept/deep/d.cy.js", string.Empty);
        File.CreateSymbolicLink(_temp.Combine("cypress/e2e/hidden.cy.js"), _temp.Combine("cypress/e2e/kept/p.cy.js"));
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ {block} }} }};\n");

        var kept = _temp.Combine("cypress/e2e/kept");

        File.SetUnixFileMode(kept, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        try
        {
            Assert.SkipWhen(File.Exists(Path.Combine(kept, "p.cy.js")), "This user looks past a directory's mode, as root does.");

            if (place is null)
            {
                Assert.Equal(["cypress/e2e/a.cy.js"], (await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken)).Units.Select(unit => unit.Source));
                return;
            }

            var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken));

            Assert.Equal($"Cypress's spec files could not be found: what is at '{place}' cannot be looked at or followed here, so what Cypress's own search does there cannot be told. No test was run.", listed.Message);
        }
        finally
        {
            File.SetUnixFileMode(kept, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Whether a walk leaves a directory out is asked of the directory's own path alone, as fast-glob's deep filter asks it: a
    /// walk down a chain of directories asks it once of each, in work linear in the directories, never again of each above.
    /// </summary>
    [Fact]
    public async Task Whether_a_walk_leaves_a_directory_out_is_asked_in_work_linear_in_the_directories()
        => await LinearWork.HoldsAsync(
            size =>
            {
                var start = _temp.Combine($"chain{size}");

                Directory.CreateDirectory(Path.Combine([start, "cypress", "e2e", .. Enumerable.Repeat("d", size)]));
                File.WriteAllText(Path.Combine([start, "cypress", "e2e", .. Enumerable.Repeat("d", size), "a.cy.js"]), string.Empty);
                File.WriteAllText(Path.Combine(start, "cypress.config.js"), "module.exports = { e2e: { specPattern: 'cypress/e2e/**/*.cy.js' } };\n");

                var tests = Shards.Tests(start, "cypress", _ => ["run"], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));

                return async () => Assert.Single((await _strategy.ListAsync(tests, TestContext.Current.CancellationToken)).Units);
            },
            10);

    /// <summary>A directory Cypress's search never walks into is never read, as fast-glob never reads one: one that cannot be read refuses nothing.</summary>
    [Fact]
    public async Task A_directory_the_search_never_walks_into_is_never_read()
    {
        Linked("'cypress/e2e/*.cy.js'", null);

        var tests = Tests("cypress|run") with { Files = new Unreadable("directory", _temp.Combine("cypress/e2e/sub")) };
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js"], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A pattern that begins with where the tests start, and a separator, is read from there, as Cypress takes them off it;
    /// on a Windows leg its back slashes are read as '/', as Cypress reads them there, and on any other leg they are refused.
    /// </summary>
    [Fact]
    public async Task A_pattern_from_where_the_tests_start_is_read_from_there()
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/sub/b.cy.js", string.Empty);

        var start = _temp.Path.Replace("\\", "\\\\", StringComparison.Ordinal);

        _temp.WriteFile("cypress.config.js", $"module.exports = {{ e2e: {{ specPattern: '{start}/cypress/e2e/*.cy.js' }} }};\n");
        var elsewhere = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js"], elsewhere.Units.Select(unit => unit.Source));

        _temp.WriteFile("cypress.config.js", $"module.exports = {{ e2e: {{ specPattern: ['{start}\\\\cypress\\\\e2e\\\\*.cy.js', 'cypress\\\\e2e\\\\sub\\\\*.cy.js'] }} }};\n");
        var windows = await _strategy.ListAsync(Tests("cypress|run") with { Platform = PlatformNames.Windows }, TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js", "cypress/e2e/sub/b.cy.js"], windows.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// Each configuration file Cypress looks for is read, <c>.mts</c> and <c>.cts</c> too; where more than one is there Cypress
    /// stops its run, and the leg is refused naming them in the order Cypress looks for them.
    /// </summary>
    [Theory]
    [InlineData("cypress.config.mts")]
    [InlineData("cypress.config.cts")]
    public async Task Each_configuration_file_cypress_looks_for_is_read_and_two_are_refused(string name)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/b.cy.js", string.Empty);
        _temp.WriteFile(name, "export default { e2e: { specPattern: 'cypress/e2e/a.cy.js' } };\n");

        var listing = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["cypress/e2e/a.cy.js"], listing.Units.Select(unit => unit.Source));

        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: {} };\n");

        Assert.Equal(
            $"more than one configuration file of Cypress's is where its tests start (cypress.config.js, {name}), and Cypress stops a run that finds more than one: keep one",
            _strategy.Problem(Tests("cypress|run")));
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
    /// The e2e block's <c>setupNodeEvents</c> hook, whose returned object Cypress takes as its configuration, is refused where
    /// it may give one other than the block's text: where it returns a value - an object, its config, a call's, an arrow
    /// function's expression - changes its config - a member assigned, updated, deleted or called, or assigned through a
    /// pattern - hands it on, or names <c>arguments</c> or <c>eval</c>; where it is not written out in the block - a name, a
    /// call, a getter, a name alone - and where its parameters are other than plain names. Each refusal names the shard form
    /// that splits such a leg, never the pattern the block writes.
    /// </summary>
    [Theory]
    [InlineData("setupNodeEvents(on, config) { return { ...config, specPattern: 'src/**/*.cy.ts' }; }", HookReturns)]
    [InlineData("setupNodeEvents(on, config) { return config; }", HookReturns)]
    [InlineData("setupNodeEvents(on, config) { return require('./cypress/plugins/index.js')(on, config); }", HookReturns)]
    [InlineData("setupNodeEvents(on, config) { if (config.isTextTerminal) return config }", HookReturns)]
    [InlineData("setupNodeEvents(on, config) { on('task', { log(message) { return null; } }); if (config.isTextTerminal) { return config.env; } }", HookReturns)]
    [InlineData("setupNodeEvents: (on, config) => ({ ...config, specPattern: 'src/**/*.cy.ts' })", HookReturns)]
    [InlineData("setupNodeEvents: async (on, config) => { on('task', {}); return config; }", HookReturns)]
    [InlineData("setupNodeEvents(on, config) { config.specPattern = 'src/**/*.cy.ts'; }", HookChanges)]
    [InlineData("setupNodeEvents: function (on, config) { config.env.specs = 'src'; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { config.specPattern += ',src/**/*.cy.ts'; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { config.excludeSpecPattern ||= 'cypress/e2e/a.cy.js'; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { config.retries++; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { delete config.excludeSpecPattern; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { [config.specPattern] = ['src/**/*.cy.ts']; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { Object.assign(config, { specPattern: 'src/**/*.cy.ts' }); }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { plugin(on, config); }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { const given = config; given.specPattern = 'src/**/*.cy.ts'; }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { config.env.set('specs', 'src'); }", HookChanges)]
    [InlineData("setupNodeEvents(on, config) { arguments[1].specPattern = 'src/**/*.cy.ts'; }", HookUnnamed)]
    [InlineData("setupNodeEvents(on, config) { eval('config.specPattern = 1'); }", HookUnnamed)]
    [InlineData("setupNodeEvents: require('./cypress/plugins/index.js')", HookElsewhere)]
    [InlineData("setupNodeEvents: plugins", HookElsewhere)]
    [InlineData("setupNodeEvents", HookElsewhere)]
    [InlineData("get setupNodeEvents() { return (on, config) => config; }", HookElsewhere)]
    [InlineData("setupNodeEvents(on, { env }) {}", HookParameters)]
    [InlineData("setupNodeEvents(on, config = {}) {}", HookParameters)]
    [InlineData("setupNodeEvents(on, config: object = {}) {}", HookParameters)]
    [InlineData("setupNodeEvents(on, ...rest) {}", HookParameters)]
    [InlineData("setupNodeEvents(this: void, on, config) {}", HookParameters)]
    public async Task A_hook_that_may_give_another_configuration_is_refused(string hook, string why)
    {
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: 'src/**/*.cy.js', {hook} }} }};\n");

        var refused = $"'cypress.config.ts' {why}, and what such a hook makes of the pattern Cypress finds its spec files by is not read here: {SplitIt}";

        Assert.Equal(refused, _strategy.Problem(Tests("cypress|run")));

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {refused}. No test was run.", listed.Message);
    }

    /// <summary>
    /// A <c>setupNodeEvents</c> hook written out in the e2e block - a method, <c>async</c> or not, a function or an arrow
    /// function with a body, its key a name or a string, with types said of its parameters and of what it returns or not -
    /// that returns no value of its own and reads its config by its members alone leaves the block's pattern to find the spec
    /// files: what a function, an arrow function or a method written inside it returns is none of the hook's.
    /// </summary>
    [Theory]
    [InlineData("setupNodeEvents(on, config) {}")]
    [InlineData("async setupNodeEvents(on, config) { await Promise.resolve(); }")]
    [InlineData("setupNodeEvents: function (on, config) { on('before:run', () => {}); }")]
    [InlineData("setupNodeEvents: on => { on('task', {}); }")]
    [InlineData("'setupNodeEvents': async (on, config) => { if (!config.isTextTerminal) { return; } }")]
    [InlineData("setupNodeEvents(on: Cypress.PluginEvents, config: Cypress.PluginConfigOptions): void {}")]
    [InlineData("setupNodeEvents: async (on: Cypress.PluginEvents, config?: Cypress.PluginConfigOptions): Promise<void> => { on('task', {}); }")]
    [InlineData("setupNodeEvents(on, config) { on('task', { read: (name) => { return name; }, write: function (name) { return name; }, get size() { return 1; } }); on('after:run', function done() { return 0; }); }")]
    [InlineData("setupNodeEvents(on, config) { const url = config.baseUrl + '/a'; if (config.env.retries <= 1 && config.isTextTerminal) { on('task', { url() { return url; } }); } }")]
    public async Task A_hook_that_only_reads_its_config_leaves_the_blocks_pattern(string hook)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("src/f.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: 'src/**/*.cy.js', {hook} }} }};\n");

        Assert.Null(_strategy.Problem(Tests("cypress|run")));

        var listing = await _strategy.ListAsync(Tests("cypress|run"), TestContext.Current.CancellationToken);

        Assert.Equal(["src/f.cy.js"], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>
    /// A variable of the leg's environment that Cypress reads as its specPattern, excludeSpecPattern or
    /// additionalIgnorePattern over the configuration's - one that holds anything, named <c>CYPRESS_</c> in any case and
    /// then the option's own name, or one lodash's camelCase makes it of in lower case, apostrophes taken out - is refused
    /// naming it, as one beyond ASCII that begins as such a name does is: whose upper case is <c>CYPRESS_</c> by a long s,
    /// or whose letter loses its mark.
    /// </summary>
    [Theory]
    [InlineData("CYPRESS_SPEC_PATTERN", "specPattern")]
    [InlineData("cypress_spec_pattern", "specPattern")]
    [InlineData("Cypress_Spec-Pattern", "specPattern")]
    [InlineData("CYPRESS_specPattern", "specPattern")]
    [InlineData("CYPRESS__SPEC__PATTERN__", "specPattern")]
    [InlineData("CYPRESS_SPEC_PAT'TERN", "specPattern")]
    [InlineData("CYPRESS_EXCLUDE_SPEC_PATTERN", "excludeSpecPattern")]
    [InlineData("CYPRESS_excludeSpecPattern", "excludeSpecPattern")]
    [InlineData("CYPRESS_ADDITIONAL_IGNORE_PATTERN", "additionalIgnorePattern")]
    [InlineData("CYPRESS_additionalIgnorePattern", "additionalIgnorePattern")]
    [InlineData("cypreſſ_spec_pattern", null)]
    [InlineData("cypress_spéc_pattern", null)]
    public async Task A_variable_cypress_reads_as_a_pattern_is_refused(string name, string? option)
    {
        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: { specPattern: 'src/**/*.cy.js' } };\n");

        var tests = Setting((name, "src/**/*.cy.js"), ("CYPRESS_BASE_URL", "http://localhost:3000"));
        var refused = option is null
            ? $"its environment sets '{name}', a name beyond ASCII that begins as those Cypress reads as options of its configuration do, and is not read here as Cypress reads one, so whether it sets the pattern its spec files are found by is not known: unset it for the leg, or {SplitIt}"
            : $"its environment sets '{name}', which Cypress reads as its {option} over the one its configuration gives, by which its spec files are found: unset it for the leg, or {SplitIt}";

        Assert.Equal(refused, _strategy.Problem(tests));

        var listed = await Assert.ThrowsAsync<HarnessException>(() => _strategy.ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal($"Cypress's spec files could not be found: {refused}. No test was run.", listed.Message);
    }

    /// <summary>
    /// A variable Cypress reads as no pattern of its spec files leaves the configuration's to find them: one that holds
    /// nothing, one named past <c>CYPRESS_</c> as neither option nor what camelCase makes either of - a digit is a word of
    /// its own, an apostrophe joins what it stands between - one of another option, one without the prefix, and one beyond
    /// ASCII whose upper case does not begin as Cypress's names do.
    /// </summary>
    [Theory]
    [InlineData("CYPRESS_SPEC_PATTERN", "")]
    [InlineData("CYPRESS_SPECPATTERN", "cypress/e2e/*.cy.js")]
    [InlineData("CYPRESS_SpecPattern", "cypress/e2e/*.cy.js")]
    [InlineData("CYPRESS_SPEC_PATTERN2", "cypress/e2e/*.cy.js")]
    [InlineData("CYPRESS_SPEC'PATTERN", "cypress/e2e/*.cy.js")]
    [InlineData("CYPRESS_BASE_URL", "http://localhost:3000")]
    [InlineData("CYPRESSSPEC_PATTERN", "cypress/e2e/*.cy.js")]
    [InlineData("SPEC_PATTERN", "cypress/e2e/*.cy.js")]
    [InlineData("ÇYPRESS_SPEC_PATTERN", "cypress/e2e/*.cy.js")]
    public async Task A_variable_cypress_reads_as_no_pattern_leaves_the_configurations(string name, string value)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("src/f.cy.js", string.Empty);
        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: { specPattern: 'src/**/*.cy.js' } };\n");

        var tests = Setting((name, value));

        Assert.Null(_strategy.Problem(tests));

        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["src/f.cy.js"], listing.Units.Select(unit => unit.Source));
    }

    /// <summary>Of the variables Cypress reads as its patterns, the one a refusal names is the least name, however they come.</summary>
    [Fact]
    public void The_least_name_cypress_reads_as_a_pattern_is_the_one_refused()
    {
        _temp.WriteFile("cypress.config.js", "module.exports = { e2e: {} };\n");

        var tests = Setting(("CYPRESS_SPEC_PATTERN", "src/**/*.cy.js"), ("CYPRESS_BASE_URL", "http://localhost:3000"), ("CYPRESS_EXCLUDE_SPEC_PATTERN", "a.cy.js"), ("CYPRESS_specPattern", "src/**/*.cy.js"));

        Assert.Equal(
            $"its environment sets 'CYPRESS_EXCLUDE_SPEC_PATTERN', which Cypress reads as its excludeSpecPattern over the one its configuration gives, by which its spec files are found: unset it for the leg, or {SplitIt}",
            _strategy.Problem(tests));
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

    /// <summary>
    /// A spec file is given Cypress so that it finds that file and no other: what its reading of <c>--spec</c> takes as more
    /// than a character written as the class of that one character, a ',' so where Cypress would part its list there, and a
    /// '!' that begins the path as the choice of it alone.
    /// </summary>
    [Theory]
    [InlineData("cypress/e2e/a.cy.js", "cypress/e2e/a.cy.js")]
    [InlineData("cypress/e2e/a[1].cy.js", "cypress/e2e/a[[-[]1].cy.js")]
    [InlineData("cypress/e2e/{a}.cy.js", "cypress/e2e/[{-{]a}.cy.js")]
    [InlineData("cypress/e2e/a(b)*?|+.cy.js", "cypress/e2e/a[(-(]b[)-)][*-*][?-?][|-|][+-+].cy.js")]
    [InlineData("cypress/e2e/\"'`.cy.js", "cypress/e2e/[\"-\"]['-'][`-`].cy.js")]
    [InlineData("cypress/e2e/a\\b.cy.js", "cypress/e2e/a[\\\\-\\\\]b.cy.js")]
    [InlineData("cypress/e2e/a,b.cy.js", "cypress/e2e/a[,-,]b.cy.js")]
    [InlineData("cypress/e2e/a],b.cy.js", "cypress/e2e/a],b.cy.js")]
    [InlineData("cypress/e2e/a[b,c.cy.js", "cypress/e2e/a[[-[]b,c.cy.js")]
    [InlineData("cypress/e2e/a[],b.cy.js", "cypress/e2e/a[[-[]],b.cy.js")]
    [InlineData("!a.cy.js", "@(!)a.cy.js")]
    [InlineData("cypress/!a@b.cy.js", "cypress/!a@b.cy.js")]
    public void A_spec_file_is_given_cypress_as_itself_alone(string path, string spec)
    {
        var tests = Tests("cypress|run");
        var runs = _strategy.Give(tests, new TestListing([]), [Unit(path)], Shards.Next(tests));

        Assert.Equal(
            $"cypress run --spec {spec} --reporter junit --reporter-options mochaFile={Path.Combine(runs[0].Results, CypressShards.ReportName)}",
            Line(runs[0].Command));
        Assert.Equal(path, runs[0].Source);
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

    /// <summary>What follows a reason a pattern is not read: what is.</summary>
    private const string WriteWithThose = ", and the spec files are found here by '*', '**', '?' and '{a,b}' alone: write it with those";

    /// <summary>Why a pattern whose braces stand where fast-glob's reading of them was not read is not read.</summary>
    private const string BracesElsewhere = "whose braces are not all in its last name after a '*' or '?' there, and how Cypress's search walks and matches braces elsewhere is not read here: write each choice as a pattern of its own";

    /// <summary>Why a pattern whose braces stand in a last name that holds '**', which picomatch reads apart from their choices, is not read.</summary>
    private const string BracesGlobstar = "whose last name holds '**' with its braces, as written or once they are expanded, which Cypress's search reads one way as its braces stand and another as they expand, and which it takes is not read here: write each choice as a pattern of its own";

    /// <summary>Why a configuration that writes additionalIgnorePattern is refused, after where it writes it.</summary>
    private const string IgnoredBy = "by which Cypress's search leaves spec files out, and how its run mode gives the search that is not read here: take it out, or " + SplitIt;

    /// <summary>What ends a refusal of a leg whose spec files cannot be found from its configuration's text: what splits it.</summary>
    private const string SplitIt = "give its test settings a shard form of their own, which says how its tests are split";

    /// <summary>Why a hook that returns a value is refused.</summary>
    private const string HookReturns = "has its e2e block's setupNodeEvents return a value, which Cypress takes as its configuration";

    /// <summary>Why a hook that changes its config, or hands it on, is refused.</summary>
    private const string HookChanges = "has its e2e block's setupNodeEvents change its config or hand it on";

    /// <summary>Why a hook that names what reaches its config by no name is refused.</summary>
    private const string HookUnnamed = "has its e2e block's setupNodeEvents name arguments or eval, which reach its config by no name";

    /// <summary>Why a hook not written out in the block is refused.</summary>
    private const string HookElsewhere = "gives its e2e block's setupNodeEvents by code not written out there";

    /// <summary>Why a hook whose parameters are not plain names is refused.</summary>
    private const string HookParameters = "has its e2e block's setupNodeEvents take its parameters in a form other than plain names";

    private static TestUnit Unit(string path) => new(path, []) { Source = path, Given = path };

    /// <summary>
    /// The tree of the link tests, its configuration's e2e block writing <paramref name="specPattern"/> and
    /// <paramref name="excludeSpecPattern"/> where given: a link below the spec files back to where they are, one to a
    /// directory beside them, one named as a spec file that leads nowhere, which fast-glob neither walks nor lists, and a
    /// file named as a spec directory.
    /// </summary>
    private void Linked(string? specPattern, string? excludeSpecPattern)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e/sub/b.cy.js", string.Empty);
        _temp.WriteFile("shared/c.cy.js", string.Empty);
        _temp.WriteFile("cypress/e2e.js", string.Empty);
        TestLinks.DirectoryLink(_temp.Combine("cypress/e2e/sub/loop"), _temp.Combine("cypress/e2e"));
        TestLinks.DirectoryLink(_temp.Combine("cypress/e2e/linked"), _temp.Combine("shared"));
        Directory.CreateDirectory(_temp.Combine("gone"));
        TestLinks.DirectoryLink(_temp.Combine("cypress/e2e/gone.cy.js"), _temp.Combine("gone"));
        Directory.Delete(_temp.Combine("gone"));

        var block = new List<string>();

        if (specPattern is not null)
        {
            block.Add($"specPattern: {specPattern}");
        }

        if (excludeSpecPattern is not null)
        {
            block.Add($"excludeSpecPattern: {excludeSpecPattern}");
        }

        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ {string.Join(", ", block)} }} }};\n");
    }

    /// <summary>
    /// The tree of the file link tests, its configuration's e2e block writing <paramref name="specPattern"/>: a spec file, a
    /// link among them to a file elsewhere, and links among them that lead nowhere, round to themselves and below a file -
    /// symbolic links, which Windows without developer mode does not let this user make, where the test is skipped.
    /// </summary>
    private void FileLinked(string specPattern)
    {
        _temp.WriteFile("cypress/e2e/a.cy.js", string.Empty);
        _temp.WriteFile("shared/b.cy.js", string.Empty);
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(_temp.Combine("cypress/e2e/b.cy.js"), _temp.Combine("shared/b.cy.js"));
            File.CreateSymbolicLink(_temp.Combine("cypress/e2e/gone.cy.js"), _temp.Combine("shared/gone.cy.js"));
            File.CreateSymbolicLink(_temp.Combine("cypress/e2e/round.cy.js"), _temp.Combine("cypress/e2e/round.cy.js"));
            File.CreateSymbolicLink(_temp.Combine("cypress/e2e/below.cy.js"), _temp.Combine("shared/b.cy.js/c.cy.js"));
        });
        _temp.WriteFile("cypress.config.ts", $"module.exports = {{ e2e: {{ specPattern: {specPattern} }} }};\n");
    }

    /// <summary>
    /// This machine's file system, but for <paramref name="place"/>, which cannot be read here as <paramref name="what"/>
    /// says: a directory's entries, what a name is - no file and no directory to the asks of whether one is there, as this
    /// machine answers them for a path this process may not look at - where a link leads, or, as <c>gone</c>, what an entry
    /// its directory read gives is, which the one ask finds nothing at, as at a name this machine cannot look at again, or,
    /// as <c>own</c>, the kind a link is of itself, which the one look finds nothing at, as at a link gone since, or, as
    /// <c>hidden</c>, what an entry its directory read gives is, which the one ask finds nothing at and this machine hides,
    /// as a held isolation can answer where its listing and its ask spell a name each its own way, or, as <c>untold</c>,
    /// such an entry whether this machine hides cannot be told, as where the walk to it cannot follow a link on the way.
    /// Every other ask is passed on to <paramref name="inner"/>, this machine's file system where none is given.
    /// </summary>
    private sealed class Unreadable(string what, string place, IFileSystem? inner = null) : PassThroughFileSystem(inner ?? new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override bool FileExists(string path) => !Is("name", path) && base.FileExists(path);

        public override bool DirectoryExists(string path) => !Is("name", path) && base.DirectoryExists(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden) => Is("directory", path) ? throw Denied(path) : base.EnumerateFiles(path, recursive, hidden);

        public override IEnumerable<string> EnumerateDirectories(string path) => Is("directory", path) ? throw Denied(path) : base.EnumerateDirectories(path);

        public override PathKind KindOf(string path) => Is("name", path) ? throw Denied(path) : Is("gone", path) || Is("hidden", path) || Is("untold", path) ? PathKind.None : base.KindOf(path);

        public override bool IsHidden(string path) => Is("untold", path) ? throw new IOException($"Where '{path}' leads cannot be told.") : Is("hidden", path) || base.IsHidden(path);

        public override PathKind KindOf(string path, bool linkKind) => linkKind && IsOwn(path) ? PathKind.None : base.KindOf(path, linkKind);

        /// <summary>Each place the walk of links raised it could not see past, in order.</summary>
        public List<UntoldPathException> Raised { get; } = [];

        public override string ResolveLinks(string path) => Is("link", path) ? throw Unpassed(path) : base.ResolveLinks(path);

        public override string ResolveLinks(string path, Action<string, string> followed) => Is("link", path) ? throw Unpassed(path) : base.ResolveLinks(path, followed);

        private bool Is(string kind, string path)
            => string.Equals(what, kind, StringComparison.Ordinal) && string.Equals(Path.GetFullPath(path), Path.GetFullPath(place), StringComparison.Ordinal);

        private static UnauthorizedAccessException Denied(string path) => new($"Access to the path '{path}' is denied.");

        /// <summary>What the walk of links raises at a directory on the way to <paramref name="path"/> it is denied passing: untold, denied.</summary>
        private UntoldPathException Unpassed(string path)
        {
            var untold = new UntoldPathException(path, Path.GetDirectoryName(Path.GetFullPath(path))!, "is a directory this process may not pass through, so a link past it cannot be followed", Denied(path));
            Raised.Add(untold);
            return untold;
        }

        /// <summary>Whether <paramref name="path"/> is the link at the place, as the walk of links names it: the directory it is in with every link along that followed.</summary>
        private bool IsOwn(string path)
            => string.Equals(what, "own", StringComparison.Ordinal)
                && string.Equals(path, Path.Join(LinkPaths.Resolve(Path.GetDirectoryName(Path.GetFullPath(place))!), Path.GetFileName(place)), StringComparison.Ordinal);
    }

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }

    /// <summary><c>cypress run</c>'s tests, whose processes start with <paramref name="variables"/> set, in the order given.</summary>
    private SplitTests Setting(params (string Name, string? Value)[] variables)
        => Tests("cypress|run") with
        {
            Variable = name => variables.FirstOrDefault(variable => variable.Name == name).Value,
            Variables = () => variables.Select(variable => new KeyValuePair<string, string?>(variable.Name, variable.Value)),
        };
}
