using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which units each kind of change runs, for every strategy this build has (<see cref="TestShardStrategies.All"/>): the
/// graph's answer to a change made in the strategy's project (<see cref="IListsItsFixture"/>), and the units of what its
/// runner really listed that hold those tests (<see cref="ITestShardStrategy.Holding"/>). A strategy with no row in
/// <see cref="Rows"/> is red.
/// </summary>
public sealed class AffectedKindsTests
{
    /// <summary>What a test is given to read by, a text: nothing binds the file of that name to it.</summary>
    private const string ByText = "kinds.txt";

    private static readonly (string Path, string Text) Header = ("kinds.h", $"#pragma once\n\ninline int kinds(const char* text)\n{{\n    return text != nullptr ? 1 : 0;\n}}\n");

    /// <summary>One strategy's project, and what is changed in it.</summary>
    /// <param name="Test">The file of the test that is changed.</param>
    /// <param name="Import">What brings the helper in: what stands in that file, and what stands there then.</param>
    /// <param name="Call">What of the test calls the helper with <see cref="ByText"/>: what stands there, and what stands there then.</param>
    /// <param name="Helper">The helper's file, which holds a <c>1</c> it answers.</param>
    /// <param name="Own">What of the test itself is changed, once it calls the helper.</param>
    /// <param name="More">What adds a test beside it: what stands there, and what stands there then; at the file's end where the first is empty.</param>
    /// <param name="Units">The units that hold the test.</param>
    /// <param name="WithMore">The units that hold a test added beside it: the file or the class both are in, and none where a unit is one test, for its listing has it not.</param>
    private sealed record Row(string Test, (string Was, string Now) Import, (string Was, string Now) Call, (string Path, string Text) Helper, (string Was, string Now) Own, (string Was, string Now) More, IReadOnlyList<string> Units, IReadOnlyList<string> WithMore)
    {
        /// <summary>Whether its C# is bound by the compiler, as a tree's is.</summary>
        public bool Compiled => Test.EndsWith(".cs", StringComparison.Ordinal);
    }

    private static readonly Dictionary<string, Row> Rows = new(StringComparer.Ordinal)
    {
        [nameof(BoostTestShards)] = Cpp("BOOST_CHECK(add(1, 2) == 3);", "BOOST_CHECK(kinds(\"kinds.txt\") > 0);", ("add(1, 2)", "add(2, 1)"), "BOOST_AUTO_TEST_CASE(kinds_more) { BOOST_CHECK(true); }", "shop/adds"),
        [nameof(Catch2Shards)] = Cpp("REQUIRE(2 + 2 == 4);", "REQUIRE(kinds(\"kinds.txt\") > 0);", ("2 + 2", "3 + 1"), "TEST_CASE(\"kinds more\") { REQUIRE(true); }", "Adds"),
        [nameof(CtestShards)] = Cpp("CHECK(add(1, 2) == 3);", "CHECK(kinds(\"kinds.txt\") > 0);", ("add(1, 2)", "add(2, 1)"), "TEST_CASE(\"kinds more\") { CHECK(true); }", "doc"),
        [nameof(DoctestShards)] = Cpp("CHECK(add(1, 2) == 3);", "CHECK(kinds(\"kinds.txt\") > 0);", ("add(1, 2)", "add(2, 1)"), "TEST_CASE(\"kinds more\") { CHECK(true); }", "adds"),
        [nameof(GoogleTestShards)] = Cpp("EXPECT_EQ(2, 1 + 1);", "EXPECT_EQ(1, kinds(\"kinds.txt\"));", ("1 + 1", "2 + 0"), "TEST(Math, KindsMore) { EXPECT_TRUE(true); }", "Math.Adds"),

        [nameof(CypressShards)] = JavaScript("cypress/e2e/sub/b.cy.js", "../../../kinds", "expect(2 * 3).to.equal(6);", "it", ["cypress/e2e/sub/b.cy.js"], byFile: true),
        [nameof(JasmineShards)] = JavaScript("spec/sub/bSpec.js", "../../kinds", "expect(2 * 3).toBe(6);", "it", ["order multiplies"], byFile: false),
        [nameof(JestShards)] = JavaScript("c.test.js", "./kinds", "expect(2 * 3).toBe(6);", "test", ["c.test.js"], byFile: true),
        [nameof(MochaShards)] = JavaScript("test/sub/b.spec.js", "../../kinds", "assert.equal(2 * 3, 6);", "it", ["pending multiplies"], byFile: false),
        [nameof(NodeTestShards)] = JavaScript("test/sub/b_test.js", "../../kinds", "assert.equal(2 * 3, 6);", "test", ["test/sub/b_test.js"], byFile: true),
        [nameof(PlaywrightShards)] = JavaScript("e2e/sub/b.spec.js", "../../kinds", "test('signs in', () => {", "test", ["[phone] › e2e/sub/b.spec.js", "[web] › e2e/sub/b.spec.js"], byFile: true) with { Own = ("'kinds.txt');", "'kinds.txt'); kinds('');") },
        [nameof(VitestShards)] = new(
            "src/Cart.spec.ts",
            ("import { Cart } from './cart';", "import { Cart } from './cart';\nimport { kinds } from './kinds';"),
            ("cart.add(1);", "cart.add(kinds('kinds.txt'));"),
            ("src/kinds.ts", "export function kinds(text: string): number {\n  return text.length > 0 ? 1 : 0;\n}\n"),
            ("toBe(1)", "toEqual(1)"),
            (string.Empty, "\nit('kinds more', () => {});\n"),
            ["src/Cart.spec.ts"],
            ["src/Cart.spec.ts"]),

        [nameof(PestShards)] = new(
            "shop/tests/Feature/CartTest.php",
            ("use App\\Cart;", "use App\\Cart;\nuse App\\Kinds;"),
            ("expect(2 * 3)", "expect(2 * 3 * Kinds::of('kinds.txt'))"),
            ("shop/src/Kinds.php", "<?php\n\nnamespace App;\n\nfinal class Kinds\n{\n    public static function of(string $text): int\n    {\n        return $text === '' ? 0 : 1;\n    }\n}\n"),
            ("2 * 3", "3 * 2"),
            (string.Empty, "\nit('has more', function () {\n    expect(true)->toBeTrue();\n});\n"),
            ["P\\Shop\\tests\\Feature\\CartTest"],
            ["P\\Shop\\tests\\Feature\\CartTest"]),
        [nameof(PhpUnitShards)] = new(
            "tests/CartTest.php",
            ("use PHPUnit\\Framework\\TestCase;", "use App\\Kinds;\nuse PHPUnit\\Framework\\TestCase;"),
            ("assertGreaterThan(0, $amount)", "assertGreaterThan(0, $amount * Kinds::of('kinds.txt'))"),
            ("src/Kinds.php", "<?php\n\nnamespace App;\n\nfinal class Kinds\n{\n    public static function of(string $text): int\n    {\n        return $text === '' ? 0 : 1;\n    }\n}\n"),
            ("assertGreaterThan(0,", "assertGreaterThan(-1,"),
            ("    public function testWaits()", "    public function testMore(): void { $this->assertTrue(true); }\n\n    public function testWaits()"),
            ["App\\Tests\\CartTest"],
            ["App\\Tests\\CartTest"]),

        [nameof(PytestShards)] = new(
            "tests/test_cart.py",
            ("from shop.cart import Cart, CartCase\n", "from shop.cart import Cart, CartCase\nfrom shop.kinds import kinds\n"),
            ("assert add(1, 2) == 3", "assert add(1, 2) == 3 * kinds(\"kinds.txt\")"),
            PythonKinds,
            ("add(1, 2)", "add(2, 1)"),
            (string.Empty, "\n\ndef test_kinds_more():\n    assert True\n"),
            ["tests/test_cart.py::test_adds"],
            []),
        [nameof(UnittestShards)] = Unittest("tests.sub.test_deep.Deep.test_deep", []),
        [nameof(ConfiguredShardStrategy)] = Unittest("tests.sub.test_deep.Deep", ["tests.sub.test_deep.Deep"]),

        [nameof(DartShards)] = Dart,
        [nameof(FlutterShards)] = Dart,

        [nameof(TestingPlatformShards)] = Dotnet,
        [nameof(VstestShards)] = Dotnet,
        [nameof(XunitShards)] = Dotnet,
    };

    private static (string Path, string Text) PythonKinds => ("src/shop/kinds.py", "def kinds(text):\n    return 1 if text else 0\n");

    private static Row Dart => new(
        "test/c_test.dart",
        ("void main() {", "import 'package:units/kinds.dart';\n\nvoid main() {"),
        ("2 * 3", "2 * 3 * kinds('kinds.txt')"),
        ("lib/kinds.dart", "int kinds(String text) => text.isEmpty ? 0 : 1;\n"),
        ("2 * 3", "3 * 2"),
        ("void main() {", "void main() {\n  test('kinds more', () => expect(true, isTrue));"),
        ["test/c_test.dart"],
        ["test/c_test.dart"]);

    private static Row Dotnet => new(
        "T/Beta.cs",
        ("namespace Beta.Alpha;", "namespace Beta.Alpha;\n\nusing Helping;"),
        ("public void One() { }", "public void One() { Kinds.Of(\"kinds.txt\"); }"),
        ("T/Kinds.cs", "namespace Helping;\n\npublic static class Kinds\n{\n    public static int Of(string text) => text.Length > 0 ? 1 : 0;\n}\n"),
        ("Kinds.Of(\"kinds.txt\");", "Kinds.Of(\"kinds.txt\"); Kinds.Of(string.Empty);"),
        ("    [Fact] public void Three()", "    [Fact] public void More() { }\n    [Fact] public void Three()"),
        ["Beta.Alpha.Plain"],
        ["Beta.Alpha.Plain"]);

    /// <summary>Every strategy of this build, by its type's name, with each kind of change.</summary>
    public static TheoryData<string, string> Kinds()
    {
        var kinds = new TheoryData<string, string>();

        foreach (var strategy in TestShardStrategies.All)
        {
            foreach (var kind in (string[])["the test", "what it calls", "what it names by a text", "a test added", "a test taken out", "its file taken out"])
            {
                kinds.Add(strategy.GetType().Name, kind);
            }
        }

        return kinds;
    }

    /// <summary>
    /// A test changed, and a function it calls, each run the units that hold the test and no other; a file it only names by a
    /// text runs none; a test added runs the units that hold it, the file or the class it is in, and none where a unit is one
    /// test the listing has not; and a test, or its file, taken out runs none of what is left.
    /// </summary>
    /// <param name="name">The strategy's type's name.</param>
    /// <param name="kind">What is changed.</param>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task EachStrategy_RunsTheUnitsOfEachKindOfChange(string name, string kind)
    {
        Assert.True(Rows.TryGetValue(name, out var row), $"{name} has no row of what each kind of change runs of its project: add one to {nameof(AffectedKindsTests)}.{nameof(Rows)}.");

        var strategy = TestShardStrategies.All.Single(one => one.GetType().Name == name);
        var (project, listing) = await ListedAsync(strategy);
        var text = Edited(Edited(project.Single(file => file.Path == row.Test).Text, row.Import), row.Call);
        var before = Of(row, [.. project.Where(file => file.Path != row.Test), (row.Test, text), row.Helper, (ByText, "one\n"), .. row.Compiled ? [("T/Usings.cs", "global using Xunit;\n")] : Array.Empty<(string, string)>()]);
        var more = Changed(row, before, (row.Test, row.More.Was.Length == 0 ? text + row.More.Now : Edited(text, row.More)));

        var (was, now) = kind switch
        {
            "the test" => (before, Changed(row, before, (row.Test, Edited(text, row.Own)))),
            "what it calls" => (before, Changed(row, before, (row.Helper.Path, Edited(row.Helper.Text, ("1", "2"))))),
            "what it names by a text" => (before, Changed(row, before, (ByText, "two\n"))),
            "a test added" => (before, more),
            "a test taken out" => (more, before),
            _ => (before, before.Without(row.Test)),
        };

        IReadOnlyList<string> expected = kind switch
        {
            "the test" or "what it calls" => row.Units,
            "a test added" => row.WithMore,
            _ => [],
        };

        var affected = now.AffectedSince(was, [.. now.ChangesSince(was)]);

        var held = affected.Tests.SelectMany(test => strategy.Holding(listing, AffectedTest.Of(test)).Select(unit => (unit.Name, Test: test))).ToList();
        var ran = held.Select(unit => unit.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        Assert.True(
            expected.Order(StringComparer.Ordinal).SequenceEqual(ran, StringComparer.Ordinal),
            $"It runs [{string.Join(", ", ran)}], where [{string.Join(", ", expected)}] hold it:\n{string.Join('\n', held.Select(unit => $"{unit.Name}: {unit.Test.Path}:{unit.Test.Start}, by {string.Join(" / ", AffectedTree.Said(affected.PathOf(unit.Test)))}").Distinct(StringComparer.Ordinal))}");
        Assert.Empty(affected.Doubts);
    }

    /// <summary>
    /// What a change of a file that calls what makes a test for each of its callers runs: the file's own units; and, where
    /// its top calls it otherwise and it still does, the shared test, whose units are those of each caller's file. Where it
    /// calls it no more, no other caller's, for that test runs there as it did; and so where a group is taken out with its
    /// call, though the one at the file's top stands as it stood: what a group's body does as the file loads can keep the whole
    /// file from loading, which a test of the file tells, where a test taken out leaves nothing to tell
    /// (<see cref="EachStrategy_RunsTheUnitsOfEachKindOfChange"/>). A change of what makes the test runs every caller's, whatever became of a
    /// call in the same change. Red where what a call made is held to be the file's once the call is gone.
    /// </summary>
    /// <param name="was">How the file calls it.</param>
    /// <param name="now">How it does then.</param>
    /// <param name="made">Whether what makes the test changes too.</param>
    /// <param name="runs">What is chosen: the file's "own", or "each" caller's, the shared test among them.</param>
    [Theory]
    [InlineData("shared();", "", false, "own")]
    [InlineData("shared();", "", true, "each")]
    [InlineData("shared();", "test.describe('more', () => { shared(); });", false, "each")]
    [InlineData("shared();\ntest.describe('more', () => { shared(); });", "shared();", false, "own")]
    [InlineData("shared();\ntest.describe('more', () => { shared(); });", "shared();", true, "each")]
    [InlineData("shared();\ntest.describe('more', () => { shared(); });", "test.describe('more', () => { shared(); });", false, "each")]
    [InlineData("shared();", "shared();", true, "each")]
    public async Task ACallOfWhatMakesASharedTest_RunsWhatTheChangeOfItReaches_AndAnotherCallersOnlyWhereThatTestIsOtherwise(string was, string now, bool made, string runs)
    {
        const string Test = "e2e/sub/b.spec.js", Helper = "e2e/shared.js";
        var strategy = TestShardStrategies.All.Single(one => one is PlaywrightShards);
        var (project, listing) = await ListedAsync(strategy);
        var text = Edited(project.Single(file => file.Path == Test).Text, ("shared();", was));
        var before = AffectedTree.Of([.. project.Where(file => file.Path != Test), (Test, text)]);
        var after = before.With((Test, Edited(text, (was, now))), (Helper, made ? Edited(before.TextOf(Helper), ("'is shared', () => {", "'is shared', () => { String(1);")) : before.TextOf(Helper)));
        var affected = after.AffectedSince(before, [.. after.ChangesSince(before)]);
        string[] own = ["[phone] › e2e/sub/b.spec.js", "[web] › e2e/sub/b.spec.js"], others = ["[phone] › e2e/a.spec.js", "[web] › e2e/a.spec.js"];

        var units = affected.Tests.SelectMany(test => strategy.Holding(listing, AffectedTest.Of(test))).Select(unit => unit.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

        // The shared test is held by each file it runs in, so where it is chosen the other caller's file runs too.
        Assert.Equal(runs == "each", affected.Tests.Any(test => test.Path == Helper));
        Assert.Equal((runs == "own" ? own : others.Concat(own)).Order(StringComparer.Ordinal), units);
    }

    /// <summary>A strategy's project and what its runner listed of it, by the one class that names it.</summary>
    private static async Task<(IReadOnlyList<(string Path, string Text)> Project, TestListing Listing)> ListedAsync(ITestShardStrategy strategy)
    {
        var lister = (IListsItsFixture)Activator.CreateInstance(typeof(AffectedKindsTests).Assembly.GetTypes()
            .Single(type => !type.IsAbstract && type.GetInterfaces().Contains(typeof(IListsItsFixture<>).MakeGenericType(strategy.GetType()))))!;

        try
        {
            return (lister.Project, (await lister.ListedAsync(TestContext.Current.CancellationToken)) with { StartsIn = string.Empty });
        }
        finally
        {
            (lister as IDisposable)?.Dispose();
        }
    }

    private static AffectedTree Of(Row row, (string Path, string Text)[] files) => row.Compiled ? AffectedTree.Bound(files) : AffectedTree.Of(files);

    private static AffectedTree Changed(Row row, AffectedTree tree, (string Path, string Text) file) => row.Compiled ? tree.BoundWith(file) : tree.With(file);

    /// <summary><paramref name="text"/> with the first of what stood there made what stands there then; red where it does not stand there.</summary>
    private static string Edited(string text, (string Was, string Now) edit)
    {
        var at = text.IndexOf(edit.Was, StringComparison.Ordinal);

        Assert.True(at >= 0, $"'{edit.Was}' is not in the file to change.");
        return string.Concat(text.AsSpan(0, at), edit.Now, text.AsSpan(at + edit.Was.Length));
    }

    private static Row Cpp(string check, string call, (string Was, string Now) own, string more, string unit)
        => new("units.cpp", ("#include", "#include \"kinds.h\"\n#include"), (check, $"{check} {call}"), Header, own, (string.Empty, $"\n{more}\n"), [unit], []);

    /// <summary>A row of a JavaScript project: <paramref name="check"/>, which the call to the helper follows, stands in the test, or begins it.</summary>
    private static Row JavaScript(string test, string helper, string check, string makes, IReadOnlyList<string> units, bool byFile)
        => new(
            test,
            (string.Empty, $"const {{ kinds }} = require('{helper}');\n"),
            (check, $"{check} kinds('kinds.txt');"),
            ("kinds.js", "function kinds(text) {\n  return text.length > 0 ? 1 : 0;\n}\n\nmodule.exports = { kinds };\n"),
            ("2 * 3", "3 * 2"),
            (string.Empty, $"\n{makes}('kinds more', () => {{}});\n"),
            units,
            byFile ? units : []);

    private static Row Unittest(string unit, IReadOnlyList<string> withMore)
        => new(
            "tests/sub/test_deep.py",
            ("import unittest\n", "import unittest\n\nfrom shop.kinds import kinds\n"),
            ("self.assertTrue(True)", "self.assertEqual(kinds(\"kinds.txt\"), 1)"),
            PythonKinds,
            ("self.assertEqual(", "self.assertIs("),
            (string.Empty, "\n    def test_kinds_more(self):\n        self.assertTrue(True)\n"),
            [unit],
            withMore);
}
