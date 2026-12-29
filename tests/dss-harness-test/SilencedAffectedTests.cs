using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// What runs where a mark that has a runner run a test alone comes off, goes on or moves (<see cref="CodebaseAffectedSilenced"/>):
/// the tests it had silenced, in its file or in every file run with it, as each framework reads the mark, and no other.
/// </summary>
public sealed class SilencedAffectedTests
{
    private const string Beside = "test('beside', () => {});\ntest.describe('group', () => { test('in it', () => {}); });\n";
    private const string Elsewhere = "test('elsewhere', () => {});\n";

    private static readonly string Playwright = Import("@playwright/test");

    private static string Import(string module) => $"import {{ test }} from '{module}';\n\n";

    /// <summary>What two files of Playwright's run, the first changed from <paramref name="was"/> to <paramref name="now"/>.</summary>
    /// <param name="was">What stands before the tests beside it, before.</param>
    /// <param name="now">What stands there after.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("test.only('one', () => {});\n", "test('one', () => {});\n", "'one', 'beside', 'in it', 'elsewhere'")]
    [InlineData("test.only('one', () => {});\n", "", "'beside', 'in it', 'elsewhere'")]
    [InlineData("test.describe.only('g', () => { test('one', () => {}); });\n", "test.describe('g', () => { test('one', () => {}); });\n", "'one', 'beside', 'in it', 'elsewhere'")]
    [InlineData("test.describe.serial.only('g', () => { test('one', () => {}); });\n", "", "'beside', 'in it', 'elsewhere'")]
    [InlineData("test('one', () => {});\n", "test.only('one', () => {});\n", "'one'")]
    [InlineData("", "test.describe.only('g', () => { test('one', () => {}); });\n", "'one'")]
    [InlineData("test.only('one', () => {});\ntest('two', () => {});\n", "test('one', () => {});\ntest.only('two', () => {});\n", "'one', 'two'")]
    [InlineData("test.only('one', () => {});\ntest.only('two', () => {});\n", "test('one', () => {});\ntest.only('two', () => {});\n", "'one'")]
    [InlineData("test.only('one', () => {});\n", "test.only('one', () => { String(1); });\n", "'one'")]
    [InlineData("test.describe.only('g', () => { test.only('one', () => {}); test('two', () => {}); });\n", "test.describe.only('g', () => { test('one', () => {}); test('two', () => {}); });\n", "'one', 'two'")]
    public void AMarkOfPlaywrights_TakenOff_RunsAllItHadSilenced_AndPutOnNoneAnew(string was, string now, string runs)
    {
        var before = AffectedTree.Of(("e2e/a.spec.ts", Playwright + was + Beside), ("e2e/z.spec.ts", Playwright + Elsewhere));

        Assert.Equal(Ordered(runs.Split(", ")), Chosen(before, before.With(("e2e/a.spec.ts", Playwright + now + Beside))));
    }

    /// <summary>How far each framework's mark reaches, its tests' framework said by the package that names it alone.</summary>
    /// <param name="package">What the package depends on.</param>
    /// <param name="marked">The marked test.</param>
    /// <param name="plain">The same with no mark.</param>
    /// <param name="elsewhere">Whether the other file's test runs again.</param>
    [Theory]
    [InlineData("mocha", "it.only", "it", true)]
    [InlineData("jasmine", "fit", "it", true)]
    [InlineData("jest", "it.only", "it", false)]
    [InlineData("jest", "fit", "it", false)]
    [InlineData("vitest", "it.only", "it", false)]
    [InlineData("cypress", "it.only", "it", false)]
    [InlineData("left-pad", "it.only", "it", false)]
    public void AMark_ReachesAsFarAsTheFrameworkItsPackageNamesReadsIt(string package, string marked, string plain, bool elsewhere)
    {
        const string Rest = "it('beside', () => {});\n";
        var before = AffectedTree.Of(
            ("package.json", $$"""{ "name": "shop", "devDependencies": { "{{package}}": "1.0.0" } }"""),
            ("test/a.test.js", $"{marked}('one', () => {{}});\n{Rest}"),
            ("test/z.test.js", "it('elsewhere', () => {});\n"));

        Assert.Equal(
            Ordered(elsewhere ? ["'one'", "'beside'", "'elsewhere'"] : ["'one'", "'beside'"]),
            Chosen(before, before.With(("test/a.test.js", $"{plain}('one', () => {{}});\n{Rest}"))));
    }

    /// <summary>Node's runner takes no notice of the mark, so nothing had been silenced.</summary>
    [Fact]
    public void AMarkOfNodes_SilencedNone()
    {
        const string Head = "import { test } from 'node:test';\n\n";
        var before = AffectedTree.Of(("test/a.test.mjs", Head + "test.only('one', () => {});\ntest('beside', () => {});\n"));

        Assert.Equal(["'one'"], Chosen(before, before.With(("test/a.test.mjs", Head + "test('one', () => {});\ntest('beside', () => {});\n"))));
    }

    /// <summary>A mark of another file of the run silences it still; one of another package's run has nothing to do with it.</summary>
    [Fact]
    public void WhereAnotherFileOfTheRunIsMarked_NothingElseRunsAgain_AndAnotherPackagesRunIsNone()
    {
        const string Package = """{ "name": "shop", "devDependencies": { "mocha": "12.0.3" } }""";
        const string Marked = "it.only('one', () => {});\nit('beside', () => {});\n", Plain = "it('one', () => {});\nit('beside', () => {});\n";
        const string Other = "it('elsewhere', () => {});\n", OtherMarked = "it.only('elsewhere', () => {});\n";
        var held = AffectedTree.Of(("a/package.json", Package), ("a/test/a.test.js", Marked), ("a/test/z.test.js", OtherMarked));
        var apart = AffectedTree.Of(("a/package.json", Package), ("a/test/a.test.js", Marked), ("b/package.json", Package), ("b/test/z.test.js", Other));

        Assert.Equal(["'one'"], Chosen(held, held.With(("a/test/a.test.js", Plain))));
        Assert.Equal(Ordered(["'one'", "'beside'"]), Chosen(apart, apart.With(("a/test/a.test.js", Plain))));
    }

    /// <summary>
    /// Where a file's tests are made by a function of the project's own, which names no framework, its package says it, for the
    /// file changed and for each other of the run; one that names two has the mark reach as the one that reaches furthest, and
    /// a file whose own code says the other is of no run of it.
    /// </summary>
    /// <param name="packages">What the package depends on.</param>
    /// <param name="given">What the project's tests take.</param>
    /// <param name="changed">Where the changed file takes <c>test</c> from.</param>
    [Theory]
    [InlineData("@playwright/test", "", "./fixtures")]
    [InlineData("@playwright/test", "{ page }", "./fixtures")]
    [InlineData("vitest @playwright/test", "{ page }", "./fixtures")]
    [InlineData("vitest @playwright/test", "", "./fixtures")]
    [InlineData("vitest @playwright/test", "{ page }", "@playwright/test")]
    public void WhereAFileSaysNoFramework_ItsPackageDoes(string packages, string given, string changed)
    {
        string Marked(string only) => $"import {{ test }} from '{changed}';\n\ntest{only}('one', ({given}) => {{}});\ntest('beside', ({given}) => {{}});\n";
        var before = AffectedTree.Of(
            ("package.json", $$"""{ "name": "shop", "devDependencies": { {{string.Join(", ", packages.Split(' ').Select(package => $"\"{package}\": \"1.0.0\""))}} } }"""),
            ("e2e/fixtures.ts", "import { test as base } from '@playwright/test';\n\nexport const test = base.extend({});\n"),
            ("e2e/a.spec.ts", Marked(".only")),
            ("e2e/z.spec.ts", $"import {{ test }} from './fixtures';\n\ntest('elsewhere', ({given}) => {{}});\n"),
            ("src/unit.test.ts", "import { test } from 'vitest';\n\ntest('unit', () => {});\n"));

        Assert.Equal(Ordered(["'one'", "'beside'", "'elsewhere'"]), Chosen(before, before.With(("e2e/a.spec.ts", Marked(string.Empty)))));
    }

    /// <summary>Pest's <c>only()</c> silences every other test of the run, and none of the group it marks, whatever holds a mark further in, as measured with Pest 5.3.7.</summary>
    /// <param name="was">What stands before the test beside it, before.</param>
    /// <param name="now">What stands there after.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("it('one', function () {})->only();", "it('one', function () {});", "'it one', 'it beside', 'it elsewhere'")]
    [InlineData("it('one', function () {})->only()->group('slow');", "", "'it beside', 'it elsewhere'")]
    [InlineData("it('one', function () {});", "it('one', function () {})->only();", "'it one'")]
    [InlineData("describe('g', function () { it('one', function () {}); })->only();", "describe('g', function () { it('one', function () {}); });", "'it one', 'it beside', 'it elsewhere'")]
    [InlineData("describe('g', function () {\n  it('one', function () {})->only();\n  it('two', function () {});\n})->only();", "describe('g', function () {\n  it('one', function () {});\n  it('two', function () {});\n})->only();", "'it one'")]
    public void AMarkOfPests_TakenOff_RunsEveryTestOfTheRunItHadSilenced(string was, string now, string runs)
    {
        const string Rest = "\nit('beside', function () {});\n";
        var before = AffectedTree.Of(
            ("composer.json", """{ "name": "shop/shop", "require-dev": { "pestphp/pest": "^5.0" } }"""),
            ("tests/ATest.php", $"<?php\n\n{was}{Rest}"),
            ("tests/ZTest.php", "<?php\n\nit('elsewhere', function () {});\n"));

        Assert.Equal(Ordered(runs.Split(", ")), Chosen(before, before.With(("tests/ATest.php", $"<?php\n\n{now}{Rest}"))));
    }

    /// <summary>A run of Pest runs the PHPUnit classes of its project too, which its mark silences with the rest; where the project names PHPUnit alone, there is no such mark.</summary>
    [Theory]
    [InlineData("pestphp/pest", "it('one', function () {})->only();", "it('one', function () {});", "'it one', testKeeps")]
    [InlineData("pestphp/pest", "it('one', function () {});", "it('one', function () {})->only();", "'it one'")]
    [InlineData("phpunit/phpunit", "it('one', function () {})->only();", "it('one', function () {});", "'it one'")]
    public void AMarkOfPests_TakenOff_RunsThePhpUnitClassesOfItsRun(string package, string was, string now, string runs)
    {
        var before = AffectedTree.Of(
            ("composer.json", $$"""{ "name": "shop/shop", "require-dev": { "{{package}}": "^5.0" } }"""),
            ("tests/ATest.php", $"<?php\n\n{was}\n"),
            ("tests/Unit/PriceTest.php", "<?php\n\nuse PHPUnit\\Framework\\TestCase;\n\nclass PriceTest extends TestCase\n{\n    public function testKeeps(): void\n    {\n        $this->assertTrue(true);\n    }\n}\n"));
        var after = before.With(("tests/ATest.php", $"<?php\n\n{now}\n"));

        Assert.Equal(Ordered(runs.Split(", ").Select(name => name.Trim('\''))), Ordered(Chosen(before, after).Select(name => name.Trim('\''))));
    }

    /// <summary>A mark within a marked group silences the rest of it, in a file that says no framework too, so taken off it runs that again.</summary>
    [Fact]
    public void AMarkWithinAMarkedGroup_OfAFileThatSaysNoFramework_RunsTheRestOfTheGroupAgain()
    {
        static string Marked(string only) => $"import {{ test }} from './fixtures';\n\ntest.describe.only('g', () => {{\n  test{only}('one', () => {{}});\n  test('two', () => {{}});\n}});\ntest('beside', () => {{}});\n";
        var before = AffectedTree.Of(("e2e/fixtures.ts", "import { test as base } from '@playwright/test';\n\nexport const test = base.extend({});\n"), ("e2e/a.spec.ts", Marked(".only")));

        Assert.Equal(Ordered(["'one'", "'two'"]), Chosen(before, before.With(("e2e/a.spec.ts", Marked(string.Empty)))));
    }

    /// <summary>Dart's <c>solo</c> silences the rest of its file, and its file alone; one that is not <c>true</c> as written says nothing.</summary>
    /// <param name="solo">What it is given.</param>
    /// <param name="beside">Whether the test beside it runs again once it is taken off.</param>
    [Theory]
    [InlineData(", solo: true", true)]
    [InlineData(", solo: true, tags: 'slow'", true)]
    [InlineData(", solo: false", false)]
    [InlineData(", skip: true", false)]
    public void ASoloOfDarts_TakenOff_RunsItsFile(string solo, bool beside)
    {
        string Code(string given) => $"import 'package:test/test.dart';\n\nvoid main() {{\n  test('one', () {{}}{given});\n  test('beside', () {{}});\n}}\n";
        var before = AffectedTree.Of(("test/a_test.dart", Code(solo)), ("test/z_test.dart", "import 'package:test/test.dart';\n\nvoid main() {\n  test('elsewhere', () {});\n}\n"));
        var after = before.With(("test/a_test.dart", Code(string.Empty)));
        var chosen = after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests;

        Assert.Equal(beside ? ["beside", "one"] : ["one"], chosen.Select(test => test.Listed.Name).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.All(chosen, test => Assert.Equal("test/a_test.dart", test.Path));
    }

    /// <summary>What a run's files are is told once, however many marks one change takes off among them.</summary>
    [Fact]
    public void TheWork_IsLinearInTheMarksTakenOff()
    {
        Assert.InRange(Steps(400), 1, 5 * Steps(100));

        static long Steps(int files)
        {
            (string Path, string Text)[] Tree(string only) => [.. Enumerable.Range(0, files).SelectMany(at => ((string, string)[])
            [
                ($"e2e/a{at}.spec.ts", $"{Playwright}test{only}('one', () => {{}});\ntest('beside', () => {{}});\n"),
                ($"e2e/z{at}.spec.ts", Playwright + Elsewhere),
            ])];
            var before = AffectedTree.Of(Tree(".only"));
            var after = before.With([.. Tree(string.Empty)]);
            var changes = after.ChangesSince(before);
            IReadOnlyDictionary<GraphAffecting, IReadOnlyList<string>> again = new Dictionary<GraphAffecting, IReadOnlyList<string>>();
            var steps = DssHarness.Core.Work.Counted(() => again = CodebaseAffectedSilenced.Of(before.Queries, after.Queries, changes));

            Assert.Equal(files * 2, again.Values.Sum(tests => tests.Count));
            return steps;
        }
    }

    /// <summary>A mark is kept in the graph on disk: a real checkout, asked since its last commit, runs what the mark had silenced.</summary>
    [Fact]
    public async Task InACheckout_WhatAMarkHadSilencedRuns()
    {
        const string Head = "const { test } = require('@playwright/test');\n\n";
        using var tree = await CodebaseGraphTree.RepositoryAsync(("e2e/a.spec.js", Head + "test.only('one', () => {});\ntest('beside', () => {});\n"), ("e2e/z.spec.js", Head + Elsewhere));
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, TestContext.Current.CancellationToken);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write("e2e/a.spec.js", Head + "test('one', () => {});\ntest('beside', () => {});\n");
        var asked = await new CheckoutAffected(tree.Harness.ContextLoader, tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.FilePermissions, tree.Harness.Platform, tree.Harness.Output)
            .AskAsync(tree.Tree, new AffectedSince("HEAD"), programs: false, TestContext.Current.CancellationToken);

        Assert.Equal(Ordered(["'one'", "'beside'", "'elsewhere'"]), Ordered(asked.Ask.Answer.Tests.Select(reach => $"'{reach.Test.Name}'")));
    }

    /// <summary>The path to a test a mark had silenced says so, by what the mark was taken off.</summary>
    [Fact]
    public void WhyASilencedTestRunsAgain_IsSaid()
    {
        var before = AffectedTree.Of(("e2e/a.spec.ts", Playwright + "test.only('one', () => {});\n"), ("e2e/z.spec.ts", Playwright + Elsewhere));
        var after = before.With(("e2e/a.spec.ts", Playwright + "test('one', () => {});\n"));
        var affected = after.AffectedSince(before, [.. after.ChangesSince(before)]);
        var path = AffectedTree.Said(affected.PathOf(affected.Tests.Single(test => test.Path == "e2e/z.spec.ts")));

        Assert.Equal(["e2e/a.spec.ts.'one' changed", "e2e/z.spec.ts.'elsewhere' runs again: a mark to run alone, taken off e2e/a.spec.ts.'one' or what holds it, had silenced it"], path);
    }

    /// <summary>The names of the tests what changed between the two trees chooses, in order.</summary>
    private static IReadOnlyList<string> Chosen(AffectedTree before, AffectedTree after)
        => Ordered(after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => $"'{test.Listed.Name}'"));

    private static IReadOnlyList<string> Ordered(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];
}
