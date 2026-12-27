using System.Text;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How Pest's tests are listed, given, held and reported, as 5.3.7 measured them (<c>fixtures/shards/pest</c>): each file a
/// unit by the class Pest makes of it, and the filter that names that class as Pest reads it.
/// </summary>
public sealed class PestShardsTests : IDisposable, IListsItsFixture<PestShards>
{
    /// <summary>
    /// Nothing it defines tells a failure of its run by its red tests alone from one beside them, so each is left untold,
    /// naming why, whatever the run ended with.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ItsFailure_IsNeverToldItsRedTestsAlone_NamingWhy(int exitCode)
    {
        const string Untold = "Pest ends 1 where a test failed, as it does for each warning, deprecation, risky or skipped test it is asked to fail for, says nothing of a coverage bound missed where a test failed, and counts what it ran at its end in words of its own, not PHPUnit's, so neither its code nor its report tells a run that failed by its red tests alone from one that failed beside them too";
        ITestShardStrategy strategy = new PestShards();

        Assert.Equal((null, Untold, Untold), (strategy.Tells, strategy.Untold, await strategy.BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    /// <summary>Where the capture says its project stood (Pest's root beside the installed vendor), as Pest spells a whole path.</summary>
    private const string Root = @"D:\a\app\app";

    /// <summary>The classes Pest's listing gives its test files, in their order: a closure file's under Pest's prefix, a test class's by its own name.</summary>
    private static readonly string[] Classes =
    [
        @"P\Shop\tests\Unit\ArchTest", @"Tests\Unit\CartClassTest", @"P\Shop\tests\Unit\DatasetsTest", @"P\Shop\tests\Unit\ExampleTest", @"P\Shop\tests\Feature\CartTest",
    ];

    private static readonly string[] Files =
    [
        "shop/tests/Unit/ArchTest.php", "shop/tests/Unit/CartClassTest.php", "shop/tests/Unit/DatasetsTest.php", "shop/tests/Unit/ExampleTest.php", "shop/tests/Feature/CartTest.php",
    ];

    private static readonly string[] Escaped =
    [
        @"Shop\\tests\\Unit\\ArchTest", @"Tests\\Unit\\CartClassTest", @"Shop\\tests\\Unit\\DatasetsTest", @"Shop\\tests\\Unit\\ExampleTest", @"Shop\\tests\\Feature\\CartTest",
    ];

    private readonly TempDirectory _temp = new();

    private readonly PestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// Pest is known by how it is started: PHP given Pest's file, by either of its paths, or its own program; either of them its
    /// batch file, which is refused only given to PHP. Not by PHPUnit's.
    /// </summary>
    [Theory]
    [InlineData("php|vendor/bin/pest", true)]
    [InlineData("vendor/bin/pest.bat", true)]
    [InlineData("php|vendor/bin/pest.bat", true)]
    [InlineData("php|vendor/pestphp/pest/bin/pest|--compact", true)]
    [InlineData("php|-d|x=y|vendor/bin/pest", true)]
    [InlineData("pest", true)]
    [InlineData("php|vendor/bin/phpunit", false)]
    [InlineData("php|app/tests", false)]
    [InlineData("php", false)]
    public void It_is_known_by_how_it_is_started(string command, bool matches)
        => Assert.Equal(matches, _strategy.Matches(Tests(command)));

    /// <summary>
    /// A listing is PHPUnit's XML, which Pest takes; each test file is a unit by its class: a test class's with the file the
    /// listing names, a closure file's with the file computed forward as Pest names it, for the listing names that one only as
    /// eval'd code. A unit is given by its class without the prefix, escaped as the filter takes it.
    /// </summary>
    [Fact]
    public async Task Each_test_file_is_a_unit_by_its_class_with_its_file()
    {
        foreach (var file in Files)
        {
            _temp.WriteFile(file, "<?php\n");
        }

        var asked = new List<string>();
        var listing = await _strategy.ListAsync(Tests("php|vendor/bin/pest|--test-directory=shop/tests|-c|shop/phpunit.xml|--colors=never", Writing(asked)), TestContext.Current.CancellationToken);

        Assert.Equal(Classes, listing.Units.Select(unit => unit.Name));
        Assert.Equal(Files, listing.Units.Select(unit => unit.Source));
        Assert.Equal(Escaped, listing.Units.Select(unit => unit.Given));
        Assert.All(listing.Units, unit => Assert.Empty(unit.Tests));
        Assert.Equal(
            [
                @"method=P\Shop\tests\Unit\ArchTest::__pest_evaluable_the_cart_is_final",
                @"method=Tests\Unit\CartClassTest::testAdds",
                @"method=Tests\Unit\CartClassTest::testAdds",
                @"method=Tests\Unit\CartClassTest::testWaits",
                @"method=P\Shop\tests\Unit\DatasetsTest::__pest_evaluable_it_holds_an_amount",
            ],
            listing.About.Take(5));
        Assert.Equal(26, listing.About.Count);
        Assert.Equal("php vendor/bin/pest --test-directory=shop/tests -c shop/phpunit.xml --colors=never --list-tests-xml={list}", asked.Single());
    }

    /// <summary>
    /// A shard is given its units by a regular expression of their classes - the prefix left out, as Pest reads a test's name -
    /// with the JUnit report and PHPUnit's log below its results, and the classes it was given kept unescaped for the log.
    /// </summary>
    [Fact]
    public void A_shards_files_are_given_by_their_class_without_the_prefix()
    {
        var tests = Tests("php|vendor/bin/pest|--test-directory=shop/tests|--compact");
        var run = Assert.Single(_strategy.Give(tests, new TestListing([]), [Unit(Classes[0], Escaped[0]), Unit(Classes[3], Escaped[3])], Shards.Next(tests)));

        Assert.Equal(Path.Combine(run.Results, PestShards.ReportName), run.Report);
        Assert.Equal(Path.Combine(run.Results, PestShards.LogName), run.About[0]);
        Assert.Equal([@"Shop\tests\Unit\ArchTest", Classes[0], @"Shop\tests\Unit\ExampleTest", Classes[3]], run.About.Skip(1));
        Assert.Equal(
            $"php vendor/bin/pest --test-directory=shop/tests --compact --log-junit={run.Report} --log-teamcity={run.About[0]} "
            + @"--filter=/^(?:Shop\\tests\\Unit\\ArchTest|Shop\\tests\\Unit\\ExampleTest)::/",
            Line(run.Command));
    }

    /// <summary>
    /// What has Pest or PHPUnit choose tests again, run them apart or in workers, stop early, run a test again, list them, run
    /// none of the project's - as the options its plugins add, which its help lists, may - or write a report each shard would
    /// write over is refused; every option the help lists is read as taking a value or not as it does, so what follows one is
    /// never taken for a path.
    /// </summary>
    [Theory]
    [InlineData("php|vendor/bin/pest|--filter=adds", "its args give '--filter', with which it chooses its tests again in each shard, and a shard is given whole files")]
    [InlineData("php|vendor/bin/pest|--dirty", "its args give '--dirty', with which it chooses its tests from what changed in the repository")]
    [InlineData("php|vendor/bin/pest|--parallel", "its args give '--parallel', with which it runs its files in workers of its own, and a shard's report is one process's")]
    [InlineData("php|vendor/bin/pest|--shard=1/2", "its args give '--shard', which splits its tests again in each shard")]
    [InlineData("php|vendor/bin/pest|--list-tests", "its args give '--list-tests', with which it lists its tests and runs none")]
    [InlineData("php|vendor/bin/pest|--log-junit=r.xml", "its args give '--log-junit', with which it writes a report where each shard would write over the others': each shard names its own")]
    [InlineData("php|vendor/bin/pest|--init", "its args give '--init', with which it writes a configuration of its own and runs no test")]
    [InlineData("php|vendor/bin/pest|--ai", "its args give '--ai', with which it runs a snippet of code as a test, and none of the project's")]
    [InlineData("php|vendor/bin/pest|--baseline", "its args give '--baseline', with which it prints where its test impact analysis is kept and runs no test")]
    [InlineData("php|vendor/bin/pest|--stop-on-failure|tests/Unit", "its args give '--stop-on-failure', with which it stops before its last test, and a shard would report fewer than it was dealt")]
    [InlineData("php|vendor/bin/pest|--test-directory=shop/tests|--compact|--profile|--testdox", null)]
    [InlineData("php|vendor/bin/pest|--coverage|--min=80|--coverage-html|{results}/coverage|--update-snapshots|--colors=never|tests/Unit", null)]
    public void What_pest_would_do_otherwise_is_refused(string command, string? problem)
        => Assert.Equal(problem, _strategy.Problem(Tests(command)));

    /// <summary>
    /// Pest's batch file given to PHP is refused before anything is built: it is text PHP prints, and no test runs. Started
    /// itself, it is handed each shard's filter as it was passed (<see cref="DssHarness.Core.Processes.BatchFiles.Line"/>).
    /// </summary>
    [Fact]
    public void A_batch_file_given_to_php_is_refused_and_one_started_is_not()
    {
        Assert.Null(_strategy.Problem(Tests("vendor/bin/pest.bat|--compact")));
        Assert.Equal(
            "'vendor/bin/pest.bat' is a batch file, which PHP prints as text and runs no test of: give PHP the path of Pest",
            _strategy.Problem(Tests("php|-n|vendor/bin/pest.bat|--compact")));
        Assert.Null(_strategy.Problem(Tests("php|-n|vendor/bin/pest|--compact")));
    }

    /// <summary>A listing that is no PHPUnit XML is refused, and no test is read as none.</summary>
    [Fact]
    public async Task A_listing_that_is_no_xml_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(Tests("php|vendor/bin/pest", new Answers((command, _) => new ShardAnswer(1, string.Empty, "Pest\\Exceptions\\TestCaseClassOrTraitNotFound"))), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal("Pest did not list its tests as XML: it exited 1: Pest\\Exceptions\\TestCaseClassOrTraitNotFound. No test was run.", refused.Message);
    }

    /// <summary>
    /// A test class the listing gives no file of its own - only eval'd code, as it gives a closure file's - is refused, for no
    /// unit could be given for it; a closure file's class is computed forward, and is not.
    /// </summary>
    [Fact]
    public async Task A_test_class_listed_with_no_file_is_refused()
    {
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => _strategy.ListAsync(
                Tests("php|vendor/bin/pest", Writing([], text => text.Replace(@"\shop\tests\Unit\CartClassTest.php""", @"\vendor\pestphp\pest\src\Factories\TestCaseFactory.php(175) : eval()'d code""", StringComparison.Ordinal))),
                TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(@"Pest lists the class 'Tests\Unit\CartClassTest' with no file, and no unit can be given for it. No test was run.", refused.Message);
    }

    /// <summary>
    /// A test was listed by the class its report gives it - its unit's name with the prefix, or without it for a test class -
    /// and by nothing its description holds.
    /// </summary>
    [Fact]
    public void A_test_was_listed_by_its_class()
    {
        Assert.Equal([Classes[3], @"Shop\tests\Unit\ExampleTest"], _strategy.ListedAs(new ReportedTest("it adds a.b", "Shop.tests.Unit.ExampleTest", 0.02)));
        Assert.Equal([@"P\Tests\Unit\CartClassTest", Classes[1]], _strategy.ListedAs(new ReportedTest(@"Adds with data set ""one""", "Tests.Unit.CartClassTest", 0.02)));
        Assert.Empty(_strategy.ListedAs(new ReportedTest("adds", null, 0.02)));
    }

    /// <summary>
    /// A test whose description holds a dot is of the class its report's <c>class</c> names, as Pest writes it: never of a
    /// class its dotted name would begin with, which may be another unit's - <c>Item.adds</c> of <c>Cart</c> is no test of
    /// <c>Cart\Item</c>.
    /// </summary>
    [Fact]
    public void A_test_is_of_the_class_its_report_names_whatever_dots_its_description_holds()
    {
        var reported = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(
            () => new MemoryStream(Encoding.UTF8.GetBytes("""<testsuites><testsuite name="Cart"><testcase name="Item.adds" class="Cart" classname="Cart" time="0.001"/></testsuite></testsuites>""")),
            reported.Add));
        Assert.Equal([@"P\Cart", "Cart"], _strategy.ListedAs(Assert.Single(reported)));
    }

    /// <summary>
    /// A test of a class Pest runs that depends on one of a class another shard was given - by its method, or by the whole
    /// class - is skipped by PHPUnit beneath Pest, as its log says, where the whole run would run it: the shard is red,
    /// naming it. One of a class the shard was given, or one no unit lists, says nothing.
    /// </summary>
    [Theory]
    [InlineData(@"Tests\Unit\CartClassTest::testWaits", @"Tests\Unit\CartClassTest::testWaits")]
    [InlineData(@"Tests\Unit\CartClassTest::class", @"Tests\Unit\CartClassTest::class")]
    [InlineData(@"Tests\Unit\CartClassTest::testGone", null)]
    [InlineData(@"P\Shop\tests\Unit\ExampleTest::__pest_evaluable_it_adds", null)]
    public async Task A_test_skipped_for_one_of_another_shards_is_said(string dependency, string? named)
    {
        foreach (var file in Files)
        {
            _temp.WriteFile(file, "<?php\n");
        }

        var tests = Tests("php|vendor/bin/pest|--test-directory=shop/tests|-c|shop/phpunit.xml", Writing([]));
        var listing = await _strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var run = Assert.Single(_strategy.Give(tests, listing, [.. listing.Units.Where(unit => unit.Name == Classes[3])], Shards.Next(tests)));

        Directory.CreateDirectory(run.Results);
        File.WriteAllText(run.About[0], $"##teamcity[testIgnored name='it uses' message='This test depends on \"{dependency}\" to pass' details=' ' duration='0' flowId='1']\n");

        Assert.Equal(
            named is null
                ? null
                : $"it skipped tests that depend on ones of other classes, which it was not given: {named}. A listing of Pest's says no test's "
                    + "dependencies, so run the leg's tests without --shards",
            _strategy.Otherwise(tests, listing, run));
    }

    /// <summary>
    /// Every test the whole run's JUnit report names - a description that holds a dot among them - was listed by the unit of
    /// its file, and every unit is reported: what a leg's shards are held to.
    /// </summary>
    [Fact]
    public async Task Every_test_of_the_whole_report_was_listed_by_the_unit_of_its_file()
    {
        foreach (var file in Files)
        {
            _temp.WriteFile(file, "<?php\n");
        }

        var listing = await _strategy.ListAsync(Tests("php|vendor/bin/pest|--test-directory=shop/tests|-c|shop/phpunit.xml", Writing([])), TestContext.Current.CancellationToken);
        var names = listing.Units.SelectMany(unit => unit.Names).ToHashSet(StringComparer.Ordinal);
        var reported = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(ShardFixtures.Text("pest", "whole-junit.xml"))), reported.Add));
        Assert.Equal(
            [Classes[4], Classes[4], Classes[0], Classes[1], Classes[1], Classes[1], .. Enumerable.Repeat(Classes[3], 10), .. Enumerable.Repeat(Classes[2], 10)],
            reported.Select(test => _strategy.ListedAs(test).FirstOrDefault(names.Contains) ?? "none"));
    }

    /// <summary>A graph test is held by the unit of its file, whatever its tests; a file the listing does not hold holds nothing.</summary>
    [Fact]
    public void A_graph_test_is_held_by_the_unit_of_its_file()
    {
        var listing = new TestListing([.. Classes.Select((name, at) => Unit(name, Escaped[at], Files[at]))]);

        Assert.Equal([Classes[3]], Named(_strategy.Holding(listing, GraphTests.In("shop/tests/Unit/ExampleTest.php"))));
        Assert.Empty(_strategy.Holding(listing, GraphTests.In("shop/tests/Unit/NothingTest.php")));
    }

    /// <summary>Pest's rule for the class it makes of a file: the path with its first letter upper-cased, the basename without <c>.php</c> and cut at its first dot, separators as backslashes, nothing but letters, digits and backslashes, under <c>P\</c>.</summary>
    [Theory]
    [InlineData("shop/tests/Unit/ExampleTest.php", @"P\Shop\tests\Unit\ExampleTest")]
    [InlineData("tests/Unit/ExampleTest.php", @"P\Tests\Unit\ExampleTest")]
    [InlineData(@"tests\Unit\Some.Name.php", @"P\Tests\Unit\Some")]
    [InlineData("tests/Feature/cart.test.php", @"P\Tests\Feature\cart")]
    [InlineData("tests/Unit/my-test.php", @"P\Tests\Unit\mytest")]
    public void The_class_of_a_file_is_computed_forward_as_pest_names_it(string path, string name)
        => Assert.Equal(name, PestShards.ClassOf(path));

    /// <inheritdoc/>
    /// <remarks>Pest lists the fixture's project, below its own root as where it was measured, as its capture shows.</remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
    {
        AffectedProjects.CopyTo(AffectedProjects.Folder(nameof(PestShards)), _temp);

        return _strategy.ListAsync(Tests("php|vendor/bin/pest|--test-directory=shop/tests|-c|shop/phpunit.xml", Writing([])), cancellationToken);
    }

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(PestShards));

    private static TestUnit Unit(string name, string given, string? source = null) => new(name, []) { Given = given, Source = source };

    private static IEnumerable<string> Named(IEnumerable<TestUnit> units) => units.Select(unit => unit.Name);

    private static string Line(TestCommand command) => string.Join(' ', [command.Program, .. command.Arguments]);

    /// <summary>
    /// Says what Pest says of its listing: writes the capture as <paramref name="changed"/> makes it, with its files placed
    /// (<see cref="Placed"/>), exits 0, and keeps the command's line with the listing's path taken out.
    /// </summary>
    private Answers Writing(List<string> asked, Func<string, string>? changed = null)
        => new((command, _) =>
        {
            var list = command.Arguments.Single(argument => argument.StartsWith("--list-tests-xml=", StringComparison.Ordinal))["--list-tests-xml=".Length..];

            asked.Add(Line(command).Replace(list, "{list}", StringComparison.Ordinal));
            var text = ShardFixtures.Text("pest", "list-tests.xml");

            File.WriteAllText(list, Placed(changed is null ? text : changed(text)));

            return new ShardAnswer(0, string.Empty, string.Empty);
        });

    /// <summary>
    /// <paramref name="capture"/> as Pest writes it here: each file it names below the project's root (a value of an attribute,
    /// as every one of the capture's is) below the test's own, with this system's separator - the capture is of Windows.
    /// </summary>
    private string Placed(string capture)
    {
        var text = new StringBuilder();
        var at = 0;

        for (var found = capture.IndexOf(Root, StringComparison.Ordinal); found >= 0; found = capture.IndexOf(Root, at, StringComparison.Ordinal))
        {
            var end = capture.IndexOf('"', found);

            text.Append(capture, at, found - at).Append(_temp.Path).Append(capture[(found + Root.Length)..end].Replace('\\', Path.DirectorySeparatorChar));
            at = end;
        }

        return text.Append(capture, at, capture.Length - at).ToString();
    }

    private SplitTests Tests(string command, Answers? answers = null)
    {
        var words = command.Split('|');

        return Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
