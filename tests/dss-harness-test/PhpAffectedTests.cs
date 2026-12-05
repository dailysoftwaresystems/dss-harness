using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What PHP's implementation says for a change to be followed to the tests it affects: the paths its code makes, what a
/// runner lists each test by, what runs around one, and where code is found by no name a reference writes.
/// </summary>
public sealed class PhpAffectedTests
{
    /// <summary>
    /// A path is what the code joins - by <c>.</c>, the file's own folder and those above it, PHP's separator, and the calls
    /// that keep, join or clean one, each told by the whole name the file gives it - and each text of it is part of it and
    /// no name of its own.
    /// </summary>
    [Fact]
    public void APath_IsWhatTheCodeJoins_AndItsTextsAreNoNamesOfTheirOwn()
    {
        var extract = Read("src/Repo/Loader.php", """
            <?php
            namespace App;
            use Symfony\Component\Filesystem\Path;
            function joined() {
                $a = __DIR__ . '/data/a.json';
                $b = \dirname(__dir__) . DIRECTORY_SEPARATOR . 'b.json';
                $c = DirName(__FILE__, 3) . '/c/c.json';
                $d = realpath(__DIR__ . '/../d/d.json');
                $e = new \SplFileInfo('e/' . 'e.json');
                $f = Path::join(__DIR__, 'f', 'f.json');
                $g = Path::canonicalize('g/../h/h.json');
                $i = storage_path('app/i.json');
                return (base_path() . '/j') . '/j.json';
            }
            """);

        Assert.Equal(
            [
                Path("data/a.json", 5, beside: true), Path("../b.json", 6, beside: true), Path("../../c/c.json", 7, beside: true), Path("../d/d.json", 8, beside: true),
                Path("e/e.json", 9), Path("f/f.json", 10, beside: true), Path("h/h.json", 11), Path("app/i.json", 12), Path("j/j.json", 13),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("/data/a.json", true), ("b.json", true), ("/c/c.json", true), ("/../d/d.json", true), ("e/", true), ("e.json", true), ("f", true), ("f.json", true),
                ("g/../h/h.json", true), ("app/i.json", true), ("/j", true), ("/j.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false) => new(names, line) { Node = "php:App.joined", Beside = beside };
    }

    /// <summary>
    /// A value the reader does not see is any folder before the first name, any names between two, and the rest of a name
    /// or every file after the last - in a string's hole, a <c>${name}</c> among them, as between two texts - and a path
    /// none of whose names is seen is none.
    /// </summary>
    [Fact]
    public void AValueNotSeen_BeforeBetweenAndAfterAPathsNames_IsAnyOfThem()
    {
        var extract = Read("src/Loader.php", """
            <?php
            function computed($name, $dir) {
                $a = "$dir/schemas/a.json";
                $b = getcwd() . '/b/b.json';
                $c = 'data/' . $name . '/c.json';
                $d = __DIR__ . "/d/{$name}.json";
                $e = "logs/${name}";
                $f = __DIR__ . "/{$name}Test.php";
                $g = "$name-$dir";
                $h = 'k/' . new Name() . '/k.json';
                return $dir . '/' . $name;
            }
            """);

        Assert.Equal(
            [
                Path("schemas/a.json", 3), Path("b/b.json", 4), Path("data", 5, within: "**/c.json"), Path("d", 6, beside: true, within: "**/*.json"),
                Path("logs", 7, within: "**"), Path(".", 8, beside: true, within: "**/*Test.php"), Path("k", 10, within: "**/k.json"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("/schemas/a.json", true), ("/b/b.json", true), ("data/", true), ("/c.json", true), ("/d/", true), (".json", true), ("logs/", true), ("/", true),
                ("/", false), ("Test.php", true), ("-", false), ("k/", true), ("/k.json", true),
            ],
            Joined(extract));

        // The variable a ${name} reads by its name is no constant of the code's.
        Assert.Equal(["getcwd", "Name"], extract.References.Select(reference => reference.Name));

        static ExtractPath Path(string names, int line, bool beside = false, string? within = null) => new(names, line) { Node = "php:computed", Beside = beside, Within = within };
    }

    /// <summary>
    /// A folder PHP lists - by its functions and its iterators, whatever their case, and by Laravel's <c>File</c>; the
    /// file's own, though no text names it - is everything in it, or its own files where that is all the call gives; a
    /// pattern PHP looks for is what it matches,
    /// the Safe library's function by the name the file gives it among them.
    /// </summary>
    [Fact]
    public void AFolderListed_AndAPatternLookedFor_AreWhatTheyHoldAndMatch()
    {
        var extract = Read("tests/Cases.php", """
            <?php
            namespace App;
            use Illuminate\Support\Facades\File;
            use function Safe\glob as look;
            function listed($dir) {
                $a = scandir(__DIR__ . '/cases');
                $b = OpenDir('b');
                $c = \dir('c/c');
                $d = new \RecursiveDirectoryIterator('fixtures');
                $e = File::files('lang/en');
                $f = File::allFiles(resource_path('views'));
                $g = glob(__DIR__ . '/sql/*.sql');
                $h = look("$dir/pages/*.yaml");
                $i = new \GlobIterator('img/**/[ab].{png,jpg}');
                $j = scandir(__DIR__);
                $k = scandir(dirname(__FILE__, 2));
                return File::glob('lang/*.php');
            }
            """);

        Assert.Equal(
            [
                Path("cases", 6, "**", beside: true), Path("b", 7, "**"), Path("c/c", 8, "**"), Path("fixtures", 9, "**"), Path("lang/en", 10, "*"), Path("views", 11, "**"),
                Path("sql", 12, "*.sql", beside: true), Path("pages", 13, "*.yaml"), Path("img", 14, "**/*.*"),
                Path(".", 15, "**", beside: true), Path("..", 16, "**", beside: true), Path("lang", 17, "*.php"),
            ],
            extract.Paths);
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));

        static ExtractPath Path(string names, int line, string within, bool beside = false) => new(names, line) { Node = "php:App.listed", Beside = beside, Within = within };
    }

    /// <summary>
    /// What joins no path makes none, and leaves each text its own: a class of another library named as one that does, or
    /// as a function of PHP's, a method of a value, text put together for a reader, an address, and one text alone.
    /// </summary>
    [Fact]
    public void WhatMakesNoPath_LeavesEachTextItsOwn()
    {
        var extract = Read("src/Other.php", """
            <?php
            namespace App;
            use Lib\Glob;
            use Lib\Path;
            function other($rows, $x) {
                $a = implode(', ', $rows);
                $b = $x->join('b/b', 'b.json');
                $c = Path::join('c', 'c.json');
                $d = new Glob('d/*.php');
                $e = sprintf('%s/e/%s.json', $x, $x);
                $f = 'Hello ' . $x . ', welcome';
                $g = 'http://example.com/' . $x;
                return files('h/h.json');
            }
            """);

        Assert.Null(extract.Paths);
        Assert.Equal(
            [
                (", ", false), ("b/b", false), ("b.json", false), ("c", false), ("c.json", false), ("d/*.php", false), ("%s/e/%s.json", false),
                ("Hello ", false), (", welcome", false), ("http://example.com/", false), ("h/h.json", false),
            ],
            Joined(extract));
    }

    /// <summary>
    /// An inclusion the reader follows is an import alone, no string of it a literal and no path of it one the code makes;
    /// one of a text alone, which PHP looks for along its include_path and where it runs, is the file beside it, else those
    /// whose path ends so; and what the code says of one it computes is a path as any other is, its file's own where the
    /// file's top does nothing a node stands for.
    /// </summary>
    [Fact]
    public void AnInclusion_IsAnImportOrAPath_NeverBoth()
    {
        const string Text = """
            <?php
            require __DIR__ . '/lib/a.php';
            require dirname(__FILE__) . '/b.php';
            require 'lib/a.php';
            require __DIR__ . "/commands/{$name}.php";
            """;
        var extract = Read("src/boot.php", Text);

        Assert.Equal(
            [
                new ExtractImport(CodeImportForms.Relative, "lib/a.php", 2),
                new ExtractImport(CodeImportForms.Relative, "b.php", 3),
                new ExtractImport(CodeImportForms.Relative, "lib/a.php", 4),
                new ExtractImport(CodeImportForms.Ending, "lib/a.php", 4) { Fallback = true },
            ],
            extract.Imports);
        Assert.Equal([new ExtractPath("commands", 5) { Beside = true, Within = "**/*.php" }], extract.Paths);
        Assert.Equal([("/commands/", true), (".php", true)], Joined(extract));
        Assert.Equal([new ExtractDynamic(5, "an inclusion of a file whose path the code computes", PhpReading.UnfollowedInclude) { Reflects = true }], extract.Dynamic);

        Assert.Equal(
            [("file:lib/a.php", 4, CodeConfidences.Unique)],
            Imports(Link(("src/boot.php", Text), ("lib/a.php", "<?php\n"))));
        Assert.Equal(
            [("file:src/lib/a.php", 2, CodeConfidences.Exact), ("file:src/lib/a.php", 4, CodeConfidences.Exact)],
            Imports(Link(("src/boot.php", Text), ("src/lib/a.php", "<?php\n"), ("lib/a.php", "<?php\n"))));

        static IEnumerable<(string, int, string)> Imports(CodeGraphLinked linked)
            => linked.Edges.Where(edge => edge is { From: "file:src/boot.php", Kind: CodeEdgeKinds.Imports }).Select(edge => (edge.To, edge.Line, edge.Confidence)).OrderBy(edge => edge.Line);
    }

    /// <summary>
    /// PHPUnit's tests are listed by their names, as only a test class runs them, with what their marks say, an attribute's
    /// by whatever name the file imports it as and an annotation's alike: the title, where it is no argument's; whether
    /// there are cases; the class's groups and then their own, each once. A method it runs no test as is listed by nothing.
    /// </summary>
    [Fact]
    public void APhpUnitTest_IsListedByItsName_WithWhatItsMarksSay()
    {
        var extract = Read("tests/CartTest.php", Cart);

        Assert.Equal(
            [
                Row("testAdds", tags: "cart,small,slow,named"),
                Row("adds_each", title: "Adds each row", cases: true),
                Row("testOne", cases: true),
                Row("empties", title: "Empties it.", cases: true, tags: "cart,small,old"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["php:Tests.CartTest", .. RunnerTestRow.Of(extract).Select(row => row.Id)], extract.Nodes.Where(node => node.Test).Select(node => node.Id.Whole()));
        Assert.Null(extract.Problem("php", CodeFileText.Lines(Cart).Count));

        static RunnerTestRow Row(string name, string? title = null, bool cases = false, string tags = "cart,small")
            => new($"php:Tests.CartTest.{name}", CodeTestFrameworks.PhpUnit, name, Title: title, Cases: cases, ByType: true, Tags: tags);
    }

    /// <summary>
    /// A class's groups are held once, however many of its tests carry them: by each that adds none of its own, and before
    /// what one adds.
    /// </summary>
    [Fact]
    public void AClassesGroups_AreHeldOnce_HoweverManyTestsCarryThem()
    {
        var extract = Read("tests/CartTest.php", """
            <?php
            #[Group('cart'), Small]
            class CartTest extends TestCase
            {
                public function testA(): void {}
                #[Group('cart')]
                public function testB(): void {}
                #[Group('slow')]
                public function testC(): void {}
            }
            """);
        var tags = extract.Nodes.Select(node => node.Listed?.Tags).OfType<CodeTestNames<string>>().ToList();

        Assert.Equal(["cart,small", "cart,small", "cart,small,slow"], tags.Select(each => string.Join(',', each)));
        Assert.Same(tags[0], tags[1]);
        Assert.Same(tags[0], tags[2].Before);
    }

    /// <summary>
    /// An attribute is the class's the file says it names - by a <c>use</c> of it, under another name, in a group or of the
    /// namespace above it, or written out - and says what PHPUnit's or PHP's of its last name says only where it is that
    /// one: another library's, the global namespace's and the file's own namespace's each hand their test on, and no more.
    /// One the file says nothing of is told by its name.
    /// </summary>
    [Fact]
    public void AnAttribute_IsTheOneTheFileSaysItNames_WhateverItsLastName()
    {
        var extract = Read("tests/CartTest.php", """
            <?php
            namespace Tests;
            use Acme\{Before, DataProvider, Depends, Medium, Override, Test};
            use PHPUnit\Framework\Attributes as Unit;
            use PHPUnit\Framework\Attributes\Group as Grouped;
            use PHPUnit\Framework\Attributes\{Small as Little, Ticket};
            use Spatie\RouteAttributes\Attributes\Group;

            class CartTest extends TestCase
            {
                #[Group(prefix: 'admin'), Group('web')]
                public function testRouted(): void {}
                #[Grouped('a'), Little, Ticket('T-1'), Unit\Group('b'), \phpunit\Framework\Attributes\Group('c')]
                public function testUnits(): void {}
                #[Depends('testUnits'), Medium, DataProvider('rows')]
                public function testOthers(): void {}
                #[\Group('d'), Attributes\Group('e'), namespace\Small]
                public function testWritten(): void {}
                #[Large, TestDox('Is told by its name'), Deprecated]
                public function testUnsaid(): void {}
                #[Test]
                public function others(): void {}
                #[Before, Override]
                public function prepares(): void {}
                #[\Override]
                public function overrides(): void {}
            }
            """);

        Assert.Equal(
            [Row("testRouted"), Row("testUnits", tags: "a,small,T-1,b,c"), Row("testOthers"), Row("testWritten"), Row("testUnsaid", title: "Is told by its name", tags: "large")],
            RunnerTestRow.Of(extract));
        Assert.Equal(["testRouted", "testOthers", "testWritten", "others", "prepares"], extract.Nodes.Where(node => node.Found).Select(node => node.Name));
        Assert.DoesNotContain(extract.Nodes, node => node.WithHolder);
        Assert.Equal(
            [("overrides", CodeEdgeKinds.Overrides)],
            extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Overrides).Select(reference => (reference.Name, reference.Kind)));

        static RunnerTestRow Row(string name, string? title = null, string? tags = null)
            => new($"php:Tests.CartTest.{name}", CodeTestFrameworks.PhpUnit, name, Title: title, ByType: true, Tags: tags);
    }

    /// <summary>
    /// An annotation is read in the one comment PHP gives of its declaration - the last that <c>/**</c> and white space
    /// begin, above its attributes or below them - by the class it names, where the file says which. One whose name the
    /// file says nothing of, and a note, a documentation's tag or a word only describes by, hands nothing on, whatever
    /// follows it; nor does a name that does not begin its line, or that anything but its arguments follows.
    /// </summary>
    [Theory]
    [InlineData("/** @Route */", true)]
    [InlineData("/** @Route (\"/a\") */", true)]
    [InlineData("/** @\\Route */", true)]
    [InlineData("/** @OA\\Get */", true)]
    [InlineData("/** @Author */", true)]
    [InlineData("/** @Deprecated */", true)]
    [InlineData("/** @Target(\"CLASS\") */", false)]
    [InlineData("/** @On(\"CLASS\") */", false)]
    [InlineData("/** @\\Deprecated */", false)]
    [InlineData("/** @NoDiscard */", false)]
    [InlineData("/** @Copyright */", false)]
    [InlineData("/** @InheritDoc */", false)]
    [InlineData("/** @SuppressWarnings(PHPMD) */", false)]
    [InlineData("/** @TODO */", false)]
    [InlineData("/** @TODO (A-1) write it */", false)]
    [InlineData("/** @Todo(A-1) */", false)]
    [InlineData("/** @FIXME */", false)]
    [InlineData("/** @XXX */", false)]
    [InlineData("/** @HACK */", false)]
    [InlineData("/** @NOTE */", false)]
    [InlineData("/** Ask @Route */", false)]
    [InlineData("/** @Route is one. */", false)]
    [InlineData("/** @route */", false)]
    [InlineData("/**@Route */", false)]
    [InlineData("/*  @Route */", false)]
    [InlineData("//  @Route", false)]
    [InlineData("#   @Route", false)]
    [InlineData("/** @Route */\n/** Runs. */", false)]
    [InlineData("/** Runs. */\n/** @Route */\n// Once.", true)]
    [InlineData("/** @Route */\n#[Pure]", true)]
    [InlineData("/** @Route */\n#[Pure]\n/** Runs. */", false)]
    [InlineData("/** Runs. */\n#[Pure]\n/** @Route */", true)]
    [InlineData("/** @Route */\n\n#[Pure]\n\n", true)]
    public void AnAnnotation_IsOneOfItsDocumentation_ByTheClassItNames(string above, bool found)
    {
        var extract = Read("src/a.php", $$"""
            <?php
            namespace App;
            use Acme\{Author, Deprecated};
            use Doctrine\Common\Annotations\Annotation\Target as On;
            use JetBrains\PhpStorm\Pure;
            use OpenApi\Annotations as OA;

            {{above}}
            function a() {}
            """);

        Assert.Equal(found, Assert.Single(extract.Nodes, node => node.Name == "a").Found);
    }

    /// <summary>
    /// An annotation of PHPUnit's is one as PHPUnit reads it: in the case it writes it in, with nothing or a blank after it,
    /// in the documentation alone - the last <c>/**</c> comment after the code before the method, blank lines or none - and
    /// the rest of its line its value, in which there is no other.
    /// </summary>
    [Theory]
    [InlineData("/** @test */", true)]
    [InlineData("/** @test adds a row */", true)]
    [InlineData("/** Adds a row, @test */", true)]
    [InlineData("/** @testing, then @test */", true)]
    [InlineData("/** @group slow @test */", false)]
    [InlineData("/** @Test */", false)]
    [InlineData("/** @test(1) */", false)]
    [InlineData("/** @test1 */", false)]
    [InlineData("/** @tests */", false)]
    [InlineData("/**@test */", false)]
    [InlineData("/*  @test */", false)]
    [InlineData("//  @test", false)]
    [InlineData("#   @test", false)]
    [InlineData("/** @test */\n/** Adds a row. */", false)]
    [InlineData("/** @test */\n", true)]
    [InlineData("/** @test */\n\n// Adds a row.\n", true)]
    [InlineData("/** @test */\n\n/** Adds a row. */", false)]
    [InlineData("/** @test */\npublic $rows;", false)]
    public void AnAnnotationOfPhpUnits_IsOneAsPhpUnitReadsIt(string above, bool test)
        => Assert.Equal(test, Assert.Single(Read("tests/ATest.php", $"<?php\nclass ATest extends TestCase {{\n{above}\npublic function adds() {{}}\n}}\n").Nodes, node => node.Name == "adds").Test);

    /// <summary>
    /// A line of twenty thousand annotations costs its length: the first is the line's own, and what follows it its value,
    /// in which each of the others is nothing. To read each with what follows it would write some gigabytes, where reading
    /// the file writes less than a quarter of one.
    /// </summary>
    [Fact]
    public void ALineOfManyAnnotations_CostsItsLength()
    {
        var text = $"<?php\nclass ATest extends TestCase {{\n/** {string.Concat(Enumerable.Repeat("@test ", 20_000))}*/\npublic function adds() {{}}\n}}\n";
        var before = GC.GetAllocatedBytesForCurrentThread();
        var extract = Read("tests/ATest.php", text);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(Assert.Single(extract.Nodes, node => node.Name == "adds").Test);
        Assert.True(allocated < 256 * 1024 * 1024, $"it allocated {allocated} bytes");
    }

    /// <summary>
    /// A text that names nothing - a blank one given as a dataset, a test to depend on or a data provider - is no
    /// reference, and its file's extract is a sound one.
    /// </summary>
    [Theory]
    [InlineData("it('a', fn () => 1)->with(' ');")]
    [InlineData("it('a', fn () => 1)->depends(' ');")]
    [InlineData("class ATest extends TestCase { #[DataProvider(' ')] public function testA() {} }")]
    [InlineData("class ATest extends TestCase { #[DataProviderExternal(Rows::class, ' ')] public function testA() {} }")]
    [InlineData("class ATest extends TestCase { #[Depends(' ')] public function testA() {} }")]
    [InlineData("class ATest extends TestCase {\n/** @dataProvider */\npublic function testA() {} }")]
    [InlineData("class ATest extends TestCase {\n/** @depends Rows:: */\npublic function testA() {} }")]
    [InlineData("class ATest extends TestCase {\n/** @depends ::class */\npublic function testA() {} }")]
    public void ABlankText_NamesNothing(string code)
    {
        var text = $"<?php\n{code}\n";
        var extract = Read("tests/ATest.php", text);

        Assert.Single(RunnerTestRow.Of(extract));
        Assert.DoesNotContain(extract.References, reference => string.IsNullOrWhiteSpace(reference.Name));
        Assert.Null(extract.Problem("php", CodeFileText.Lines(text).Count));
    }

    /// <summary>
    /// A test calls each data provider and each test it depends on that its marks name, in an attribute or an annotation:
    /// its class's own, or the one of the class the mark names - by its whole name in an annotation.
    /// </summary>
    [Fact]
    public void ATest_CallsTheProvidersAndTheTestsItsMarksName()
    {
        var extract = Read("tests/CartTest.php", Cart);

        Assert.Equal(
            [
                ("adds_each", "rows", "this", null, 22), ("adds_each", "all", "type", "Tests.Rows", 23),
                ("testOne", "testAdds", "this", null, 28),
                ("empties", "rows", "this", null, 34), ("empties", "all", "type", "Tests.Rows", 35), ("empties", "testAdds", "this", null, 36),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls)
                .Select(reference => (extract.Nodes.Single(node => node.Id == reference.From).Name, reference.Name, reference.Qualifier!.Kind, extract.Written(reference.Qualifier), reference.Line)));

        var linked = Link(("tests/CartTest.php", Cart), ("tests/Rows.php", "<?php\nnamespace Tests;\nclass Rows { public static function all(): array { return []; } }\n"));

        Assert.Equal(
            [
                ("php:Tests.CartTest.adds_each", "php:Tests.CartTest.rows"), ("php:Tests.CartTest.adds_each", "php:Tests.Rows.all"), ("php:Tests.CartTest.empties", "php:Tests.CartTest.rows"),
                ("php:Tests.CartTest.empties", "php:Tests.CartTest.testAdds"), ("php:Tests.CartTest.empties", "php:Tests.Rows.all"), ("php:Tests.CartTest.testOne", "php:Tests.CartTest.testAdds"),
            ],
            linked.Edges.Where(edge => edge is { Kind: CodeEdgeKinds.Calls, Confidence: CodeConfidences.Exact }).Select(edge => (edge.From, edge.To))
                .OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// A test that depends on every test of a class refers to that class, named by an attribute's argument or, by its whole
    /// name, in an annotation - whatever that says of the result it is given.
    /// </summary>
    [Fact]
    public void ATestThatDependsOnAClass_RefersToIt()
    {
        var linked = Link(
            ("tests/CartTest.php", """
                <?php
                namespace Tests\Cart;
                use PHPUnit\Framework\Attributes\DependsOnClass;
                use Tests\Shop\OpenTest;
                class CartTest extends TestCase
                {
                    #[DependsOnClass(OpenTest::class)]
                    public function testMarked(): void {}
                    /**
                     * @depends \Tests\Shop\OpenTest::class
                     */
                    public function testNamed(): void {}
                    /** @depends !clone Tests\Shop\OpenTest::class */
                    public function testCloned(): void {}
                }
                """),
            ("tests/OpenTest.php", "<?php\nnamespace Tests\\Shop;\nclass OpenTest extends TestCase { public function testOpens(): void {} }\n"));

        Assert.Equal(
            [
                ("php:Tests.Cart.CartTest.testMarked", 7, CodeConfidences.Exact), ("php:Tests.Cart.CartTest.testNamed", 10, CodeConfidences.Exact),
                ("php:Tests.Cart.CartTest.testCloned", 13, CodeConfidences.Exact),
            ],
            linked.Edges.Where(edge => edge is { To: "php:Tests.Shop.OpenTest", Kind: CodeEdgeKinds.References }).Select(edge => (edge.From, edge.Line, edge.Confidence)).OrderBy(edge => edge.Line));
    }

    /// <summary>
    /// No value is made of an interface, a trait or an abstract class itself, and one is of any other class, whatever else
    /// it says, and of an enum.
    /// </summary>
    [Fact]
    public void ATypeNoValueIsMadeOf_SaysSo()
    {
        var extract = Read("src/types.php", """
            <?php
            interface Opens {}
            trait Keeps {}
            abstract class Base {}
            abstract readonly class Held {}
            enum Suit { case Hearts; }
            class Plain extends Base {}
            final readonly class Last {}
            """);

        Assert.Equal(
            [("Opens", true), ("Keeps", true), ("Base", true), ("Held", true), ("Suit", false), ("Plain", false), ("Last", false)],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Type).Select(node => (node.Name, node.Unmade)));
    }

    /// <summary>
    /// A class that extends a TestCase, or is named for a test and extends a class, is a test class others are built on;
    /// any other that extends a class may be one, and so may its tests, which the linker finds to be where a test class is
    /// among its bases, in whatever file; a trait's are a test class's that uses it. A class that extends none, an interface
    /// and an enum hold no test, nor does a method with no body; and no runner runs an abstract class's, an interface's or
    /// a trait's own.
    /// </summary>
    [Fact]
    public void ATestClass_IsOneByItsBasesInAnyFile()
    {
        const string Base = """
            <?php
            namespace Tests;
            abstract class Feature extends \PHPUnit\Framework\TestCase
            {
                use Checks;
                public function testBase(): void {}
                abstract public function testLater(): void;
            }
            trait Checks
            {
                public function testNamed(): void {}
                #[Test]
                public function marked(): void {}
            }
            interface Opens { public function testOpens(): void; }
            class Plain { public function testPlain(): void {} }
            enum Suit { public function testSuit(): void {} }
            """;
        const string Built = """
            <?php
            namespace Tests;
            class Orders extends Middle
            {
                public function testOpens(): void { (new \Shop)->open(); }
                private function testHidden(): void {}
            }
            abstract class Middle extends Feature {}
            class ShopTest extends Fixture { public function testShop(): void {} }
            """;
        const string Code = """
            <?php
            class Shop extends Model { public function open(): void {} public function testMode(): void { $this->open(); } }
            class Model {}
            """;
        var extract = Read("tests/Feature.php", Base);
        var built = Read("tests/Orders.php", Built);

        Assert.Equal(
            [
                ("php:Tests.Feature", "test base none"), ("php:Tests.Feature.testBase", "test listed"), ("php:Tests.Checks", "none"), ("php:Tests.Checks.testNamed", "listed"),
                ("php:Tests.Checks.marked", "test listed"), ("php:Tests.Opens", "none"),
            ],
            Marks(extract));
        Assert.Equal(
            [
                ("php:Tests.Orders", "byType"), ("php:Tests.Orders.testOpens", "byType listed"), ("php:Tests.Middle", "byType none"),
                ("php:Tests.ShopTest", "test base"), ("php:Tests.ShopTest.testShop", "test listed"),
            ],
            Marks(built));
        Assert.All(RunnerTestRow.Of(extract).Concat(RunnerTestRow.Of(built)), row => Assert.True(row.ByType, row.Id));
        Assert.Equal([("php:Shop", "byType"), ("php:Shop.testMode", "byType listed")], Marks(Read("src/Shop.php", Code)));

        var linked = Link(("tests/Feature.php", Base), ("tests/Orders.php", Built), ("src/Shop.php", Code));

        Assert.Equal(
            [("php:Tests.Orders.testOpens", "php:Shop.open")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Tests).Select(edge => (edge.From, edge.To)));

        static IEnumerable<(string, string)> Marks(FileExtract extract)
            => extract.Nodes.Where(node => Marked(node).Length > 0).Select(node => (node.Id.Whole(), Marked(node)));

        // Each mark a node has, in one text.
        static string Marked(ExtractNode node)
        {
            (bool Has, string Name)[] marks = [(node.Test, "test"), (node.TestByType, "byType"), (node.TestBase, "base"), (node.RunsNone, "none"), (node.Listed is not null, "listed")];
            return string.Join(' ', marks.Where(mark => mark.Has).Select(mark => mark.Name));
        }
    }

    /// <summary>
    /// What PHP, PHPUnit and Laravel call with no name of it written runs with its type: a constructor, a destructor and
    /// every other method whose name begins with <c>__</c>, anywhere; a method of PHP's own interfaces, in a type built on
    /// another or a trait; what stands around a class's tests, by its name or its mark; and a trait's method named for it.
    /// </summary>
    [Fact]
    public void WhatRunsWithItsType_SaysSo()
    {
        var extract = Read("src/Types.php", """
            <?php
            class Built extends Base
            {
                public function __construct() {}
                public function __destruct() {}
                public function __get($name) {}
                public static function setUpBeforeClass(): void {}
                protected function SetUp(): void {}
                /** @before */
                protected function prepare(): void {}
                #[\PHPUnit\Framework\Attributes\AfterClass]
                public static function done(): void {}
                public function offsetGet($at): mixed {}
                public function boot(): void {}
                public function Built(): void {}
            }
            class Counted implements Countable { public function count(): int { return 0; } public function tearDown(): void {} }
            trait Database
            {
                public function setUpDatabase(): void {}
                public function getIterator(): Iterator {}
                public function tearDown(): void {}
                public function database(): void {}
                public function seed(): void {}
            }
            class Plain
            {
                public function __toString(): string { return ''; }
                public function count(): int { return 0; }
                public function setUp(): void {}
            }
            function setUp() {}
            """);

        Assert.Equal(
            [
                "php:Built.__construct", "php:Built.__destruct", "php:Built.__get", "php:Built.setUpBeforeClass", "php:Built.SetUp", "php:Built.prepare", "php:Built.done",
                "php:Built.offsetGet", "php:Counted.count", "php:Database.setUpDatabase", "php:Database.getIterator", "php:Database.tearDown", "php:Plain.__toString",
            ],
            extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A class, a method or a function an attribute marks, or an annotation written as a class's name, is found by code that
    /// does not name it - one named as PHPUnit's is, whose value stands in parentheses, among them; but not for PHP's own
    /// attributes, PHPUnit's and PhpStorm's, a documentation's tag, an annotation that only describes, nor a word of the
    /// comment's own.
    /// </summary>
    [Fact]
    public void AMarkThatHandsADeclarationOn_SaysItIsFound_AndOneThatDescribesItDoesNot()
    {
        var extract = Read("src/Run.php", """
            <?php
            namespace App;
            use JetBrains\PhpStorm\Pure;
            use PHPUnit\Framework\Attributes\CoversNothing;
            use Symfony\Component\Routing\Attribute\Route;

            #[AsCommand('run')]
            class Run
            {
                #[\Override, Route('/a')]
                public function attributed() {}
                /** @Route("/b") */
                public function annotated() {}
                /**
                 * @ORM\PostLoad
                 */
                public function loaded() {}
                #[Pure] #[\ReturnTypeWillChange]
                public function pure() {}
                #[CoversNothing, Test, DataProvider('rows')]
                public function tested() {}
                /** @Group("admins") */
                public function grouped() {}
                /** @internal */
                public function inner() {}
                /** Ask @Someone */
                public function asked() {}
                /** @Someone of the team wrote this. */
                public function written() {}
                /** @SuppressWarnings(PHPMD) */
                public function quiet() {}
            }
            #[\Attribute(\Attribute::TARGET_CLASS)]
            class Marked {}
            #[Listens]
            function heard() {}
            """);

        Assert.Equal(
            ["php:App.Run", "php:App.Run.attributed", "php:App.Run.annotated", "php:App.Run.loaded", "php:App.Run.grouped", "php:App.heard"],
            extract.Nodes.Where(node => node.Found).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// Code that finds what it names while it runs is marked as such: a class, a method or a property by a variable or in
    /// braces, what a text names, PHP's reflection, what lists declarations, and what looks for one by a name the code
    /// computes - never a value called, a name a text or a <c>X::class</c> says, or another namespace's function or class.
    /// </summary>
    [Fact]
    public void WhatFindsADeclarationWhileItRuns_IsMarkedAsFindingIt()
    {
        var extract = Read("src/Find.php", """
            <?php
            namespace App;
            function find($c, $o, $n, $f) {
                new $c();
                $c::make();
                $o->$n();
                $o->{$n}();
                $a = $o->$n;
                $b = $o->{$n};
                eval($c);
                call_user_func('helper');
                call_user_func_array([$o, $n], []);
                new \ReflectionClass($c);
                \get_declared_classes();
                class_exists($c);
                \method_exists($o, $n);
                constant("App\\$n");

                $f();
                $f['k']();
                make()();
                call_user_func($f, 1);
                call_user_func($o->hooks[$n]->run);
                class_exists('App\Foo');
                enum_exists(Foo::class);
                method_exists($o, 'run');
                Lib\get_declared_classes();
                new \Reflections\Reader();
            }
            """);

        Assert.Equal(
            [
                .. Enumerable.Range(4, 9).Select(line => (line, PhpReading.VariableCall, true)),
                .. Enumerable.Range(13, 5).Select(line => (line, PhpReading.Reflection, true)),
                .. Enumerable.Range(19, 5).Select(line => (line, PhpReading.VariableCall, false)),
            ],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Kind, dynamic.Reflects)));
        Assert.Equal("a property the code names by the variable $n", extract.Dynamic[4].Why);
        Assert.Equal("a property the code names in braces", extract.Dynamic[5].Why);
        Assert.Equal("a new ReflectionClass, which looks into what is declared", extract.Dynamic[9].Why);
        Assert.Equal("a call of get_declared_classes, which lists what is declared", extract.Dynamic[10].Why);
        Assert.Equal("a call of class_exists of a name the code computes", extract.Dynamic[11].Why);
        Assert.All(extract.Dynamic, dynamic => Assert.False(dynamic.Unread));
        CodeGraphContract.Signed(new PhpExtractor(), extract, "src/Find.php");
    }

    /// <summary>
    /// A function of PHP's is told by its whole name: after a <c>\</c>, under the name a <c>use</c> gives it, and alone
    /// where none gives that name to another's; never another namespace's of its last name.
    /// </summary>
    [Fact]
    public void AFunctionOfPhps_IsToldByItsWholeName()
    {
        var extract = Read("src/find.php", """
            <?php
            namespace App;
            use function Lib\{call_user_func, class_exists as exists, define, get_declared_classes};
            use function method_exists as has;
            function find($o, $n) {
                \Call_User_Func($n);
                has($o, $n);
                call_user_func_array($n, []);
                call_user_func($n);
                exists($n);
                get_declared_classes();
                Lib\call_user_func_array($n, []);
                define('App\MADE', 1);
                \define('App\KEPT', 1);
            }
            """);

        Assert.Equal(
            [
                new ExtractDynamic(6, "a call through call_user_func", PhpReading.VariableCall),
                new ExtractDynamic(7, "a call of method_exists of a name the code computes", PhpReading.Reflection) { Reflects = true },
                new ExtractDynamic(8, "a call through call_user_func_array", PhpReading.VariableCall),
            ],
            extract.Dynamic);
        Assert.Equal(["KEPT"], extract.Nodes.Where(node => node.SubKind == "constant").Select(node => node.Name));
    }

    /// <summary>
    /// What a text left open takes in is marked unread, once a line: a bracket's, and a string's - but not what a block of
    /// its own holds, as a <c>declare</c>'s, in braces or after a colon, whose statements are read.
    /// </summary>
    [Fact]
    public void TextLeftOpen_IsMarkedUnread_AndADeclaresBlockIsRead()
    {
        var brackets = Read("src/a.php", "<?php\nfunction f() {\n    g(h([\n");
        var text = Read("src/b.php", "<?php\n$a = 'open;\nfunction f() {}\n");
        var block = Read("src/c.php", "<?php\ndeclare(ticks=1) {\n    function f() { a(); }\n    b();\n}\ndeclare(strict_types=1);\nfunction g() {}\ndeclare(ticks=2):\n    function h() {}\nenddeclare;\n");

        Assert.Equal(
            [
                new ExtractDynamic(2, "a bracket that never closes: what follows it is read as held in it", PhpReading.Unclosed) { Unread = true },
                new ExtractDynamic(3, "a bracket that never closes: what follows it is read as held in it", PhpReading.Unclosed) { Unread = true },
            ],
            brackets.Dynamic);
        Assert.Equal([new ExtractDynamic(2, "a string that never closes: what follows its quote is read as its text", PhpReading.Unclosed) { Unread = true }], text.Dynamic);
        CodeGraphContract.Signed(new PhpExtractor(), text, "src/b.php");
        Assert.Empty(block.Dynamic);
        Assert.Equal(["php:f", "php:src/c.php.(script)", "php:g", "php:h"], block.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal([("php:f", "a"), ("php:src/c.php.(script)", "b")], block.References.Select(reference => (reference.From.Whole(), reference.Name)));
        Assert.Equal(["php:src/c.php.(script)"], block.Nodes.Where(node => node.Top).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// Pest's tests are listed by what it prints - an <c>it</c>'s after that word - in their groups, outermost first, a
    /// title code makes none; with their cases, where they or a group are given some, and the groups they and the groups
    /// around them are put in, each once. What is chained on a call is its own code, and a group's hooks the group's.
    /// </summary>
    [Fact]
    public void APestTest_IsListedByWhatItPrints_WithWhatIsChainedOnIt()
    {
        const string Text = """
            <?php
            uses(Tests\Base::class);
            beforeEach(fn () => arrange());
            dataset('emails', [fn () => mail()]);
            describe('Cart', function () {
                beforeEach(function () { open(); });
                it('adds', function (string $email) { add(); })->with('emails', ['x'])->group('slow', 'cart');
                test('rows ' . $n, fn () => rows())->repeat(2);
                describe("of $kind", function () {
                    test('stays')
                        ->expect(fn () => stay())
                        ->depends('it adds');
                })->with([1]);
            })->group('cart')->afterEach(fn () => close());
            todo('later');
            arch()->expect('App')->toUseStrictTypes();
            arch('strict')->expect('App\Models')->toBeClasses();
            test('');
            test(fn () => none());
            """;
        var extract = Read("tests/CartTest.php", Text);

        Assert.Equal(
            [
                Row("'Cart'.'adds'", "it adds", "Cart", cases: true, tags: "cart,slow"),
                Row("'Cart'.'rows ' . $n", null, "Cart", cases: true, tags: "cart"),
                Row("'Cart'.\"of $kind\".'stays'", "stays", "Cart > ?", cases: true, tags: "cart"),
                Row("'later'", "later"),
                Row("arch()", null),
                Row("'strict'", "strict"),
                Row("''", null),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            [
                ("(script)", "script", false, 1, 19), ("emails", CodeSubKinds.Fixture, false, 4, 4), ("'Cart'", "testGroup", true, 5, 14), ("'adds'", "test", true, 7, 7), ("'rows ' . $n", "test", true, 8, 8),
                ("\"of $kind\"", "testGroup", true, 9, 13), ("'stays'", "test", true, 10, 12), ("'later'", "test", true, 15, 15), ("arch()", "test", true, 16, 16), ("'strict'", "test", true, 17, 17),
                ("''", "test", true, 18, 18),
            ],
            extract.Nodes.Select(node => (node.Name, node.SubKind!, node.Test, node.Start, node.End)));
        Assert.Equal(["uses", "beforeEach", "arrange", "test", "none"], Calls(extract, "(script)"));
        Assert.Equal(["mail"], Calls(extract, "emails"));
        Assert.Equal(["beforeEach", "open", "group", "afterEach", "close"], Calls(extract, "'Cart'"));
        Assert.Equal(["add", "with", "group"], Calls(extract, "'Cart'.'adds'"));
        Assert.Equal(["expect", "stay", "depends"], Calls(extract, "'Cart'.\"of $kind\".'stays'"));
        Assert.Equal(
            [(16, PhpReading.Reflection, true), (17, PhpReading.Reflection, true)],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Kind, dynamic.Reflects)));
        CodeGraphContract.Signed(new PhpExtractor(), extract, "tests/CartTest.php");
        Assert.Null(extract.Problem("php", CodeFileText.Lines(Text).Count));

        // What a test depends on, by the name that prints, is the test of its file.
        Assert.Equal(
            [("php:tests/CartTest.php.'Cart'.\"of $kind\".'stays'", "php:tests/CartTest.php.'Cart'.'adds'", 12)],
            Link(("tests/CartTest.php", Text)).Edges.Where(edge => edge.Kind == CodeEdgeKinds.References && edge.To.EndsWith(".'adds'", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To, edge.Line)));

        static RunnerTestRow Row(string id, string? name, string? groups = null, bool cases = false, string? tags = null)
            => new($"php:tests/CartTest.php.{id}", CodeTestFrameworks.Pest, name, groups, Cases: cases, Tags: tags);

        static IEnumerable<string> Calls(FileExtract extract, string from)
            => extract.References.Where(reference => reference.From == $"php:tests/CartTest.php.{from}" && reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name);
    }

    /// <summary>
    /// A Pest test a function makes is run where the function is called, in the groups its caller is in, which no text
    /// says: listed by what it prints in a group code makes, then those written around it there, so a runner that names a
    /// test by its groups takes it for any; it refers to the function and is run with it, so what reaches it leads on to the
    /// function and to whatever calls it. A dataset is none of a function's.
    /// </summary>
    [Fact]
    public void APestTestAFunctionMakes_IsListedInTheGroupsItsCallerMakes()
    {
        const string Text = """
            <?php
            function sharedTests(): void
            {
                it('pushes', function () { push(); });
                describe('when empty', function () {
                    test('is empty', fn () => empty());
                });
                dataset('kept', [1]);
            }
            describe('Stack', function () {
                sharedTests();
            });
            """;
        var extract = Read("tests/StackTest.php", Text);

        Assert.Equal(
            [
                new RunnerTestRow("php:sharedTests.'pushes'", CodeTestFrameworks.Pest, "it pushes", "?"),
                new RunnerTestRow("php:sharedTests.'when empty'.'is empty'", CodeTestFrameworks.Pest, "is empty", "? > when empty"),
            ],
            RunnerTestRow.Of(extract).OrderBy(row => row.Id, StringComparer.Ordinal));
        Assert.Equal(["php:sharedTests.'pushes'", "php:sharedTests.'when empty'"], extract.Nodes.Where(node => node.WithHolder).Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(extract.Nodes, node => node.SubKind == CodeSubKinds.Fixture);
        Assert.Equal(
            [("php:sharedTests.'pushes'", 4), ("php:sharedTests.'when empty'", 5)],
            Link(("tests/StackTest.php", Text)).Edges.Where(edge => edge is { Kind: CodeEdgeKinds.References, To: "php:sharedTests" }).Select(edge => (edge.From, edge.Line)).Order());
        Assert.Null(extract.Problem("php", CodeFileText.Lines(Text).Count));
    }

    /// <summary>
    /// A Pest test a closure the file keeps makes - given to a variable, an element or a property, or returned - runs wherever
    /// the closure is called, which no text says: listed in a group code makes, however near the group it is written in is,
    /// as one a function makes. One a closure given where it is written makes - a group's, a test's - runs there. A dataset
    /// is none of a kept closure's.
    /// </summary>
    [Fact]
    public void APestTestAKeptClosureMakes_IsListedInAGroupCodeMakes()
    {
        const string Text = """
            <?php
            $shared = function () {
                it('pushes', fn () => push());
                dataset('kept', [1]);
            };
            describe('Stack', function () use ($shared) {
                $more = static fn () => test('pops', fn () => pop());
                $shared();
                $more();
                test('peeks', function () { peek(); });
            });
            """;
        var extract = Read("tests/StackTest.php", Text);

        Assert.Equal(
            [
                new RunnerTestRow("php:tests/StackTest.php.'Stack'.'peeks'", CodeTestFrameworks.Pest, "peeks", "Stack"),
                new RunnerTestRow("php:tests/StackTest.php.'Stack'.'pops'", CodeTestFrameworks.Pest, "pops", "?"),
                new RunnerTestRow("php:tests/StackTest.php.'pushes'", CodeTestFrameworks.Pest, "it pushes", "?"),
            ],
            RunnerTestRow.Of(extract).OrderBy(row => row.Id, StringComparer.Ordinal));
        Assert.DoesNotContain(extract.Nodes, node => node.SubKind == CodeSubKinds.Fixture);
        Assert.Null(extract.Problem("php", CodeFileText.Lines(Text).Count));
    }

    /// <summary>
    /// What the code of a test's description calls is the test's own, in a string's hole and an attribute too, and a test's
    /// word there is a call like any other: only what stands after the description makes tests. A <c>dataset</c> its code
    /// names is none.
    /// </summary>
    [Fact]
    public void ACallInADescription_IsItsTests_AndMakesNone()
    {
        var extract = Read("tests/a.php", """
            <?php
            test(name('a') . it('b', fn () => held()), fn () => run());
            describe("of {$cart->kind(test('c', fn () => kept()))}", function () { test('d', fn () => within()); });
            todo([#[Kept(test('e'))] fn () => 1]);
            dataset(rows(), []);
            """);

        Assert.Equal(
            [
                ("name('a') . it('b', fn () => held())", "test"), ("\"of {$cart->kind(test('c', fn () => kept()))}\"", "testGroup"), ("'d'", "test"),
                ("[#[Kept(test('e'))] fn () => 1]", "test"),
            ],
            extract.Nodes.Where(node => node.Test).Select(node => (node.Name, node.SubKind!)));
        Assert.Equal(
            [
                ("name('a') . it('b', fn () => held())", "name it held run"), ("\"of {$cart->kind(test('c', fn () => kept()))}\"", "kind test kept"), ("'d'", "within"),
                ("[#[Kept(test('e'))] fn () => 1]", "test"), ("(script)", "dataset rows"),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).GroupBy(reference => reference.From)
                .Select(calls => (extract.Nodes.Single(node => node.Id == calls.Key).Name, string.Join(' ', calls.Select(call => call.Name)))));
    }

    /// <summary>
    /// Tests nested 2,500 deep in one another's descriptions - as the code of each, and as that of a string's hole
    /// in each - are one test, named once by all of that, in a child given a small stack: no text of it is part of another's
    /// name. Ten thousand datasets nested so are none, and none is spelled out, which would write some gigabytes: reading
    /// them all writes less than a quarter of one.
    /// </summary>
    [Fact]
    public async Task TestsInDescriptions_AndDatasetsInNames_AreNamedOnce_HoweverDeepTheyNest()
        => Assert.Equal(new ChildRunAnswer(0, "1 2499 1 4999 1 10000 True", ""), await ChildRun.MethodAsync(typeof(PhpAffectedTests), nameof(DeepDescriptions), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="TestsInDescriptions_AndDatasetsInNames_AreNamedOnce_HoweverDeepTheyNest"/>: of the tests
    /// nested as code, of those nested in holes and of the datasets in turn, how many nodes there are and how many calls;
    /// and whether reading the datasets allocated less than a quarter of a gigabyte.
    /// </summary>
    internal static string DeepDescriptions() => SmallStack.Run(() =>
    {
        const int Deep = 2_500;

        var code = Read("tests/a.php", "<?php " + string.Concat(Enumerable.Repeat("test(", Deep)) + "'b'" + new string(')', Deep) + ";");
        var holes = Read("tests/b.php", "<?php " + string.Concat(Enumerable.Repeat("test(\"{$a->b(", Deep)) + "1" + string.Concat(Enumerable.Repeat(")}\")", Deep)) + ";");
        var before = GC.GetAllocatedBytesForCurrentThread();
        var datasets = Read("tests/c.php", "<?php " + string.Concat(Enumerable.Repeat("dataset(", Deep * 4)) + "$n" + new string(')', Deep * 4) + ";");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        return string.Create(CultureInfo.InvariantCulture, $"{Counts(code)} {Counts(holes)} {Counts(datasets)} {allocated < 256 * 1024 * 1024}");

        static string Counts(FileExtract extract)
            => string.Create(CultureInfo.InvariantCulture, $"{extract.Nodes.Count} {extract.References.Count(reference => reference.Kind == CodeEdgeKinds.Calls)}");
    });

    /// <summary>A title written over lines is the same whatever the file's line endings are.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void ATitleOverLines_IsTheSame_WhateverTheFilesLineEndings(string ending)
        => Assert.Equal("a\nb", Assert.Single(RunnerTestRow.Of(Read("tests/ATest.php", $"<?php{ending}test('a{ending}b', fn () => 1);{ending}"))).Name);

    /// <summary>
    /// Each of Pest's tests is given the top of what Pest loads from its folder of tests - exactly, where it loads one file,
    /// and each a candidate where it loads several - not of a file of the name elsewhere, nor of another package's folder;
    /// and the dataset it names, wherever that is declared. A dataset no file declares shows its limit, and no file to
    /// load is no limit.
    /// </summary>
    [Fact]
    public void APestTest_IsGivenWhatPestLoads_AndTheDatasetItNames()
    {
        var linked = Link(
            ("tests/Pest.php", "<?php\nuses(Tests\\Base::class)->in('Feature');\n"),
            ("tests/Expectations.php", "<?php\nexpect()->extend('toBeOne', fn () => one());\n"),
            ("tests/Feature/Pest.php", "<?php\nother();\n"),
            ("tests/Datasets/Emails.php", "<?php\ndataset('emails', fn () => mails());\n"),
            ("tests/Feature/CartTest.php", "<?php\nit('adds', fn () => add())->with('emails');\n"),
            ("other/tests/Pest.php", "<?php\nothers();\n"),
            ("other/tests/OtherTest.php", "<?php\nit('others', fn () => 1)->with('missing');\n"),
            ("third/tests/ThirdTest.php", "<?php\nit('thirds', fn () => 1);\n"));

        Assert.Equal(
            [
                ("php:other/tests/OtherTest.php.'others'", "php:other/tests/Pest.php.(script)", CodeConfidences.Exact),
                ("php:tests/Feature/CartTest.php.'adds'", "php:tests/Datasets/Emails.php.emails", CodeConfidences.Exact),
                ("php:tests/Feature/CartTest.php.'adds'", "php:tests/Expectations.php.(script)", CodeConfidences.Candidates),
                ("php:tests/Feature/CartTest.php.'adds'", "php:tests/Pest.php.(script)", CodeConfidences.Candidates),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.References).Select(edge => (edge.From, edge.To, edge.Confidence))
                .OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
        Assert.Equal(
            ["php:other/tests/OtherTest.php.'others'"],
            linked.Signs.Where(sign => sign.Value.Contains(CodeGraphLimit.UnprovidedFixture)).Select(sign => sign.Key));
        Assert.Equal(["pest-datasets"], new PhpExtractor().Help.DoesNotSee.Where(limit => limit.Signs.Contains(CodeGraphLimit.UnprovidedFixture)).Select(limit => limit.Name));
    }

    /// <summary>
    /// <c>$this</c>, <c>self</c> and <c>static</c> written in no type - a Pest test's closure, which <c>uses()</c> binds a
    /// test case to - say a value of no type the file says, so a member of theirs is any of its name, a trait's the test
    /// case uses among them; written in a type, they are the type's own still, and no other type's member of the name.
    /// </summary>
    [Fact]
    public void ThisInNoType_IsAValueOfNoType_WhoseMembersAreFoundByTheirNames()
    {
        const string Members = "function signIn() { } static function make() { } static function reset() { } public $user; const LIMIT = 1;";
        const string Uses = "$this->signIn(); self::make(); static::reset(); $limit = self::LIMIT; return $this->user;";

        var linked = Link(
            ("src/Other.php", $"<?php\nnamespace App;\nclass Other {{ {Members} }}\n"),
            ("tests/Pest.php", "<?php\nuses(Tests\\TestCase::class)->in('Feature');\n"),
            ("tests/SignsIn.php", $"<?php\nnamespace Tests;\ntrait SignsIn {{ {Members} }}\n"),
            ("tests/TestCase.php", $"<?php\nnamespace Tests;\nclass TestCase {{ use SignsIn; function own() {{ {Uses} }} }}\n"),
            ("tests/Feature/CartTest.php", $"<?php\nit('adds', function () {{ {Uses} }});\n"));

        Assert.Equal(
            [
                ("php:Tests.TestCase.own", "php:Tests.SignsIn.$user", CodeEdgeKinds.Uses),
                ("php:Tests.TestCase.own", "php:Tests.SignsIn.LIMIT", CodeEdgeKinds.Uses),
                ("php:Tests.TestCase.own", "php:Tests.SignsIn.make", CodeEdgeKinds.Calls),
                ("php:Tests.TestCase.own", "php:Tests.SignsIn.reset", CodeEdgeKinds.Calls),
                ("php:Tests.TestCase.own", "php:Tests.SignsIn.signIn", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:App.Other.$user", CodeEdgeKinds.Uses),
                ("php:tests/Feature/CartTest.php.'adds'", "php:App.Other.LIMIT", CodeEdgeKinds.Uses),
                ("php:tests/Feature/CartTest.php.'adds'", "php:App.Other.make", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:App.Other.reset", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:App.Other.signIn", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:Tests.SignsIn.$user", CodeEdgeKinds.Uses),
                ("php:tests/Feature/CartTest.php.'adds'", "php:Tests.SignsIn.LIMIT", CodeEdgeKinds.Uses),
                ("php:tests/Feature/CartTest.php.'adds'", "php:Tests.SignsIn.make", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:Tests.SignsIn.reset", CodeEdgeKinds.Calls),
                ("php:tests/Feature/CartTest.php.'adds'", "php:Tests.SignsIn.signIn", CodeEdgeKinds.Calls),
            ],
            linked.Edges.Where(edge => edge.From is "php:Tests.TestCase.own" or "php:tests/Feature/CartTest.php.'adds'" && edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Uses)
                .Select(edge => (edge.From, edge.To, edge.Kind)).OrderBy(edge => edge.From, StringComparer.Ordinal).ThenBy(edge => edge.To, StringComparer.Ordinal));
    }

    /// <summary>
    /// A hundred thousand calls chained on one of Pest's, and as many texts joined in one path, are each read in work
    /// linear in their length - each token scanned and each name of the path joined a counted step
    /// (<see cref="LinearWork.Holds"/>), never by a clock - in a child given a small stack: the chain is one test's, and
    /// the texts are one path.
    /// </summary>
    [Fact]
    public async Task ALongChain_AndALongPath_NeverOverflowNorCrawl()
        => Assert.Equal(new ChildRunAnswer(0, "1 g 100000 1 100000", ""), await ChildRun.MethodAsync(typeof(PhpAffectedTests), nameof(LongChainAndPath), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="ALongChain_AndALongPath_NeverOverflowNorCrawl"/>: how many tests the chain is of, the tags it
    /// carries and how many calls are its own, then how many paths the texts make, and how many of them are part of one.
    /// </summary>
    internal static string LongChainAndPath() => SmallStack.Run(() =>
    {
        static (FileExtract Chain, FileExtract Path) Both(int length)
            => (Read("tests/a.php", "<?php it('a')" + string.Concat(Enumerable.Repeat("->group('g')", length)) + ";"),
                Read("src/b.php", "<?php function f() { return __DIR__" + string.Concat(Enumerable.Repeat(" . '/b'", length)) + "; }"));

        LinearWork.Holds(length => () => Both(length), 2_000, "a long chain and a long path");

        const int Long = 100_000;
        var (chain, path) = Both(Long);

        var row = Assert.Single(RunnerTestRow.Of(chain));

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{RunnerTestRow.Of(chain).Count} {row.Tags} {chain.References.Count(reference => reference.Kind == CodeEdgeKinds.Calls)} {path.Paths?.Count} {Joined(path).Count(literal => literal.Joined)}");
    });

    /// <summary>PHP's help says it reads paths and what a runner lists a test by, and every kind of mark it makes is one limit's sign.</summary>
    [Fact]
    public void ItsHelp_SaysItReadsPathsAndTests_AndNamesEachLimit()
    {
        var help = new PhpExtractor().Help;

        Assert.Equal(7, new PhpExtractor().Version);
        Assert.Contains("each path the code makes of them", help.Reads, StringComparison.Ordinal);
        Assert.Contains("what a runner lists each test by", help.Reads, StringComparison.Ordinal);
        Assert.Equal(
            [
                "inferred-types", "string-classes", "name-case", "variable-calls", "reflection", "computed-includes", "ambiguous-includes", "computed-paths", "folder-helpers",
                "other-patterns", "unclosed", "closures", "test-classes", "pest-datasets", "pest-files", "framework-calls", "template-engines",
            ],
            help.DoesNotSee.Select(limit => limit.Name));
        Assert.Equal(
            [
                (PhpReading.VariableCall, "variable-calls"), (PhpReading.Reflection, "reflection"), (PhpReading.UnfollowedInclude, "computed-includes"),
                (CodeGraphLimit.CandidateImports, "ambiguous-includes"), (PhpReading.Unclosed, "unclosed"),
            ],
            ((string[])[PhpReading.VariableCall, PhpReading.Reflection, PhpReading.UnfollowedInclude, CodeGraphLimit.CandidateImports, PhpReading.Unclosed])
                .Select(sign => (sign, Assert.Single(help.DoesNotSee, limit => limit.Signs.Contains(sign)).Name)));
    }

    /// <summary>A test class of every mark PHPUnit reads, in attributes and in annotations.</summary>
    private const string Cart = """
        <?php
        namespace Tests;

        use PHPUnit\Framework\Attributes\DataProvider;
        use PHPUnit\Framework\Attributes\DataProviderExternal;
        use PHPUnit\Framework\Attributes\Depends;
        use PHPUnit\Framework\Attributes\Group;
        use PHPUnit\Framework\Attributes\Small;
        use PHPUnit\Framework\Attributes\Test as Checked;
        use PHPUnit\Framework\Attributes\{TestDox, TestWith};
        use PHPUnit\Framework\TestCase;

        #[Group('cart'), Small]
        final class CartTest extends TestCase
        {
            #[Group('slow'), Group('cart')]
            #[Group(name: 'named')]
            public function testAdds(): void {}

            #[Checked]
            #[TestDox('Adds each row')]
            #[DataProvider('rows')]
            #[DataProviderExternal(Rows::class, 'all')]
            public function adds_each(int $n): void {}

            #[TestWith([1])]
            #[TestDox('Takes $n')]
            #[Depends('testAdds')]
            public function testOne(int $n): void {}

            /**
             * @test
             * @testdox Empties it.
             * @dataProvider rows
             * @dataProvider \Tests\Rows::all
             * @depends clone testAdds
             * @group old
             */
            public function empties($row): void {}

            /** An @testing of nothing: mail a@test here */
            public static function rows(): array { return []; }
            protected function testHidden(): void {}
            public function helper(): void {}
        }
        """;

    private static FileExtract Read(string path, string text) => new PhpExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];

    /// <summary>The files linked together, each read by PHP's implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinkerTests.Stood(CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "php", Read(file.Path, file.Text)))]));
}
