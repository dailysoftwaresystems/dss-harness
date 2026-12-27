namespace DssHarness.Tests;

/// <summary>
/// A project of tests for each runner that is started by no .NET: what its end-to-end tests run
/// (<see cref="ShardsEndToEndTests"/>) and what its captures are of (<see cref="ShardCapturesTests"/>), so both are held to
/// the same names. Each has what that runner's listing, its choosing and its report may tell apart, and units for four
/// shards.
/// </summary>
internal sealed record ShardProject
{
    /// <summary>What their runners and their package managers write, which no commit of them holds.</summary>
    public const string Ignored = "node_modules/\nvendor/\ntest-results/\nwhole.json\n.dart_tool/\nbuild/\n.phpunit.cache/\n.phpunit.result.cache\nwhole.xml\n.pytest_cache/\n__pycache__/\n";

    /// <summary>Its files, each by its path from the project's directory.</summary>
    public required IReadOnlyList<(string Path, string Text)> Files { get; init; }

    /// <summary>The units it is listed as, in order.</summary>
    public required IReadOnlyList<string> Units { get; init; }

    /// <summary>Every test the reports of its whole run name, each as often as they do, in order.</summary>
    public required IReadOnlyList<string> Reports { get; init; }

    /// <summary>
    /// The lock its package manager installs it from - its captures' directory (<see cref="ShardFixtures"/>), which it is
    /// committed in, and its name, <c>package-lock.json</c>, <c>pubspec.lock</c> or <c>composer.lock</c> - as a project's own is committed with
    /// it: every machine runs its tests on one tree of packages, the one its captures were made on, and a cache of the
    /// test's own holds what the lock names alone (<see cref="ToolCaches"/>). None where it needs no package.
    /// </summary>
    public (string Folder, string Name)? Lock { get; init; }

    /// <summary>
    /// Writes its files, and then its lock, to <paramref name="directory"/>: the lock written last, as its package manager
    /// leaves it, never older than the manifest it locks - pub takes a lock older than its <c>pubspec.yaml</c> for one that
    /// manifest has changed since, and <c>dart test</c> then resolves the project again and rewrites it, an input of the leg
    /// changed as its tests run. A copy would keep the time the fixture was written at.
    /// </summary>
    /// <param name="directory">Where they go.</param>
    public void WriteTo(TempDirectory directory)
    {
        foreach (var (path, text) in Files)
        {
            directory.WriteFile(path, text + "\n");
        }

        if (Lock is { } locked)
        {
            directory.WriteFile(locked.Name, ShardFixtures.Text(locked.Folder, locked.Name));
        }
    }
}

/// <summary>The projects (<see cref="ShardProject"/>).</summary>
internal static class ShardProjects
{
    /// <summary>What the two test frameworks of C++ are built by: the one the target links, found where this machine has it installed.</summary>
    private const string CMake = """
        cmake_minimum_required(VERSION 3.20)
        project(units CXX)
        set(CMAKE_CXX_STANDARD 17)
        find_package(@package@ REQUIRED)
        add_executable(units units.cpp)
        target_link_libraries(units PRIVATE @target@)
        foreach(config DEBUG RELEASE)
          set_target_properties(units PROPERTIES RUNTIME_OUTPUT_DIRECTORY_${config} ${CMAKE_BINARY_DIR})
        endforeach()
        """;

    /// <summary>What the two test frameworks of C++ that are headers alone are built by: the headers of the directory a variable names (<see cref="DoctestVariable"/>, <see cref="BoostVariable"/>), else those the machine has installed.</summary>
    private const string CMakeOfHeaders = """
        cmake_minimum_required(VERSION 3.20)
        project(units CXX)
        set(CMAKE_CXX_STANDARD 17)
        find_path(headers @header@ HINTS "$ENV{@variable@}" REQUIRED)
        add_executable(units units.cpp)
        target_include_directories(units SYSTEM PRIVATE ${headers})
        foreach(config DEBUG RELEASE)
          set_target_properties(units PROPERTIES RUNTIME_OUTPUT_DIRECTORY_${config} ${CMAKE_BINARY_DIR})
        endforeach()
        """;

    /// <summary>The environment variable that names the directory whose <c>doctest</c> directory holds doctest's header, where the machine has it not installed.</summary>
    public const string DoctestVariable = "DSSHARNESS_TESTS_DOCTEST";

    /// <summary>The environment variable that names the directory whose <c>boost</c> directory holds Boost's headers, where the machine has them not installed.</summary>
    public const string BoostVariable = "DSSHARNESS_TESTS_BOOST";

    private const string JavaScriptAdds = """
        test('adds', () => { expect(1 + 1).toBe(2); });

        describe('rows', () => {
          test.each(['a|b', 'c & d'])('holds %s', text => { expect(text.length).toBeGreaterThan(0); });
        });
        """;

    /// <summary>
    /// Every way GoogleTest 1.18.0 names a test it was measured to - a value-parameterised suite with a prefix, with none,
    /// with the values' own names and with a generator's, a <c>Combine</c>, typed suites with and without a prefix of their
    /// own - and a test that fails, one that skips itself, and three that are disabled, one of them by a name that holds the
    /// underscore a filter reads. Its whole run fails, as a project's that has a failing test does.
    /// </summary>
    public static ShardProject GoogleTest { get; } = new()
    {
        Files =
        [
            ("CMakeLists.txt", Linking("GTest", "GTest::gtest_main")),
            ("units.cpp", """
                // GoogleTest 1.18.0: every form its listing names a test by - a prefix, none, a custom name generator,
                // Combine, typed suites with and without a prefix - beside tests that fail, skip themselves and are disabled,
                // and a name that holds what a filter reads as its own.
                #include <gtest/gtest.h>

                #include <string>
                #include <tuple>

                TEST(Math, Adds) { EXPECT_EQ(2, 1 + 1); }

                TEST(Math, DISABLED_Divides) { FAIL(); }

                TEST(Math, Skips) { GTEST_SKIP() << "not today"; }

                TEST(Math, Fails) { EXPECT_EQ(1, 2); }

                GTEST_TEST(Math, Holds) {}

                TEST(Math, DISABLED_SkipsToo) { GTEST_SKIP(); }

                class CartTest : public testing::Test
                {
                protected:
                    int count = 0;
                };

                TEST_F(CartTest, IsEmpty) { EXPECT_EQ(0, count); }

                class ByValue : public testing::TestWithParam<int>
                {};

                TEST_P(ByValue, IsPositive) { EXPECT_GT(GetParam(), 0); }

                INSTANTIATE_TEST_SUITE_P(Some, ByValue, testing::Values(1, 2));
                INSTANTIATE_TEST_SUITE_P(Named, ByValue, testing::Values(3, 4), testing::PrintToStringParamName());

                struct ByIndex
                {
                    template <class T>
                    std::string operator()(const testing::TestParamInfo<T>& info) const
                    {
                        return "case" + std::to_string(info.index);
                    }
                };

                INSTANTIATE_TEST_SUITE_P(Custom, ByValue, testing::Values(7), ByIndex());

                INSTANTIATE_TEST_SUITE_P(, ByValue, testing::Values(5));

                class Combined : public testing::TestWithParam<std::tuple<int, char>>
                {};

                TEST_P(Combined, Holds) {}

                INSTANTIATE_TEST_SUITE_P(Combine, Combined, testing::Combine(testing::Values(1), testing::Values('a', 'b')));

                template <typename T>
                class Typed : public testing::Test
                {};

                using Types = testing::Types<int, char>;

                TYPED_TEST_SUITE(Typed, Types);
                TYPED_TEST(Typed, Holds) {}

                template <typename T>
                class TypedP : public testing::Test
                {};

                TYPED_TEST_SUITE_P(TypedP);
                TYPED_TEST_P(TypedP, Shrinks) {}
                REGISTER_TYPED_TEST_SUITE_P(TypedP, Shrinks);
                INSTANTIATE_TYPED_TEST_SUITE_P(Mine, TypedP, Types);
                // A typed suite's prefix may not be empty (a static assertion in 1.18.0): only INSTANTIATE_TEST_SUITE_P's may.

                INSTANTIATE_TEST_SUITE_P(Both_, ByValue, testing::Values(9));

                // A test whose name holds what a filter reads as its own (the underscore of a disabled one).
                TEST(WithUnderscore, DISABLED_HasUnderscore) {}
                """),
        ],
        Units =
        [
            "Both_/ByValue.IsPositive/0", "ByValue.IsPositive/0", "CartTest.IsEmpty", "Combine/Combined.Holds/0", "Combine/Combined.Holds/1",
            "Custom/ByValue.IsPositive/case0", "Math.Adds", "Math.DISABLED_Divides", "Math.DISABLED_SkipsToo", "Math.Fails", "Math.Holds", "Math.Skips",
            "Mine/TypedP/0.Shrinks", "Mine/TypedP/1.Shrinks", "Named/ByValue.IsPositive/3", "Named/ByValue.IsPositive/4", "Some/ByValue.IsPositive/0",
            "Some/ByValue.IsPositive/1", "Typed/0.Holds", "Typed/1.Holds", "WithUnderscore.DISABLED_HasUnderscore",
        ],
        Reports =
        [
            "Both_/ByValue.IsPositive/0", "ByValue.IsPositive/0", "CartTest.IsEmpty", "Combine/Combined.Holds/0", "Combine/Combined.Holds/1",
            "Custom/ByValue.IsPositive/case0", "Math.Adds", "Math.DISABLED_Divides", "Math.DISABLED_SkipsToo", "Math.Fails", "Math.Holds", "Math.Skips",
            "Mine/TypedP/0.Shrinks", "Mine/TypedP/1.Shrinks", "Named/ByValue.IsPositive/3", "Named/ByValue.IsPositive/4", "Some/ByValue.IsPositive/0",
            "Some/ByValue.IsPositive/1", "Typed/0.Holds", "Typed/1.Holds", "WithUnderscore.DISABLED_HasUnderscore",
        ],
    };

    /// <summary>Names that differ in their case alone, one of what Catch2 reads as its own, a test of sections, one of a generator, one that asserts nothing, one that is skipped and one that is hidden.</summary>
    public static ShardProject Catch2 { get; } = new()
    {
        Files =
        [
            ("CMakeLists.txt", Linking("Catch2 3", "Catch2::Catch2WithMain")),
            ("units.cpp", """
                #include <catch2/catch_test_macros.hpp>
                #include <catch2/generators/catch_generators.hpp>

                TEST_CASE("adds", "[math]") {
                    SECTION("small") { REQUIRE(1 + 1 == 2); }
                    SECTION("large") { REQUIRE(1000 + 1000 == 2000); }
                }

                TEST_CASE("Adds", "[math]") { REQUIRE(2 + 2 == 4); }

                TEST_CASE("a \"quoted\", [tagged] ~name\\with *stars* in it", "[odd]") {
                    auto value = GENERATE(1, 2);
                    REQUIRE(value > 0);
                }

                TEST_CASE("asserts nothing", "[odd]") {}
                TEST_CASE("skips", "[odd]") { SKIP("not today"); }
                TEST_CASE("is hidden", "[.][odd]") { FAIL(); }
                """),
        ],
        Units = ["Adds", "a \"quoted\", [tagged] ~name\\with *stars* in it", "adds", "asserts nothing", "skips"],
        Reports = ["Adds", "a \"quoted\", [tagged] ~name\\with *stars* in it", "adds", "asserts nothing", "skips"],
    };

    /// <summary>
    /// What Catch2 3.16.1 was measured to name: tags, a scenario, templates of each kind, fixtures, an anonymous test, one
    /// registered at run time, and names that hold what its name filter reads as its own - one of them of two lines, which no
    /// line of the file a shard is given can choose, so no leg of it is split (<see cref="ShardCapturesTests"/>). Built from
    /// the two amalgamated files Catch2 publishes, put beside it, and by no leg here.
    /// </summary>
    public static ShardProject Catch2Names { get; } = new()
    {
        Files =
        [
            ("units.cpp", """
                // Catch2 3.16.1, its two amalgamated files: how it names tags, a scenario, templates and fixtures, and names
                // that hold what its name filter reads as its own - one of them of two lines, which no name filter chooses.
                #include "catch_amalgamated.hpp"

                #include <list>
                #include <string>
                #include <vector>

                namespace {

                struct Cart
                {
                    void check() { REQUIRE(true); }
                };

                void registered()
                {
                    REQUIRE(true);
                }

                } // namespace

                TEST_CASE("adds", "[math][fast]")
                {
                    SECTION("small") { REQUIRE(1 + 1 == 2); }
                    SECTION("large") { REQUIRE(1000 + 1000 == 2000); }
                }

                SCENARIO("a cart empties", "[cart]")
                {
                    GIVEN("a cart")
                    {
                        WHEN("it is cleared") { REQUIRE(true); }
                    }
                }

                TEST_CASE_METHOD(Cart, "holds", "[.][cart]") { REQUIRE(true); }

                SCENARIO_METHOD(Cart, "sells") { REQUIRE(true); }

                TEST_CASE_PERSISTENT_FIXTURE(Cart, "keeps") { REQUIRE(true); }

                TEMPLATE_TEST_CASE("sizes", "[list]", int, double) { REQUIRE(sizeof(TestType) > 0); }

                TEMPLATE_TEST_CASE_SIG("counts", "[n]", ((int N), N), 1, 2) { REQUIRE(N > 0); }

                TEMPLATE_PRODUCT_TEST_CASE("fills", "", (std::vector, std::list), int) { REQUIRE(true); }

                TEST_CASE() { REQUIRE(true); }

                METHOD_AS_TEST_CASE(Cart::check, "checks", "[cart]")

                // REGISTER_TEST_CASE is a statement (a do/while): it registers from inside a function, here at static initialization.
                namespace
                {
                    struct Register
                    {
                        Register() { REGISTER_TEST_CASE(registered, "adds by itself"); }
                    } const register_;
                }

                TEST_CASE("skips") { SKIP("not today"); }

                TEST_CASE("fails") { REQUIRE(1 == 2); }

                TEST_CASE("asserts nothing", "[odd]") {}

                TEST_CASE("is hidden", "[.][odd]") { FAIL(); }

                // What the name filter reads as its own.
                TEST_CASE("with a, comma") { REQUIRE(true); }
                TEST_CASE("a \"quoted\" \\ backslash") { REQUIRE(true); }
                TEST_CASE("with * stars? and") { REQUIRE(true); }
                TEST_CASE("Adds", "[math]") { REQUIRE(true); }

                TEST_CASE(R"(over
                two lines)", R"([fa
                st][slow])") { REQUIRE(true); }

                TEST_CASE("caf\xc3\xa9 \xe2\x9c\x93", "[unicode]") { REQUIRE(true); }

                TEST_CASE("two [brackets] in the name", "[tagged]") { REQUIRE(true); }
                """),
        ],
        Units =
        [
            "Adds", "Anonymous test case 1", "Scenario: a cart empties", "Scenario: sells", "a \"quoted\" \\ backslash", "adds", "adds by itself",
            "asserts nothing", "café ✓", "checks", "counts - 1", "counts - 2", "fails", "fills - std::list<int>", "fills - std::vector<int>", "keeps",
            "over\ntwo lines", "sizes - double", "sizes - int", "skips", "two [brackets] in the name", "with * stars? and", "with a, comma",
        ],
        Reports =
        [
            "Adds", "Anonymous test case 1", "Scenario: a cart empties", "Scenario: sells", "a \"quoted\" \\ backslash", "adds", "adds by itself",
            "asserts nothing", "café ✓", "checks", "counts - 1", "counts - 2", "fails", "fills - std::list<int>", "fills - std::vector<int>", "keeps",
            "over two lines", "sizes - double", "sizes - int", "skips", "two [brackets] in the name", "with * stars? and", "with a, comma",
        ],
    };

    /// <summary>doctest's: names that differ in their case alone, one of what its filter reads as its own, a test of subcases, one in a suite, a template's, one that is skipped by its decorator, which no run of it runs, and one that fails.</summary>
    public static ShardProject Doctest { get; } = new()
    {
        Files =
        [
            ("CMakeLists.txt", OfHeaders("doctest/doctest.h", DoctestVariable)),
            ("units.cpp", """
                #define DOCTEST_CONFIG_IMPLEMENT_WITH_MAIN
                #include <doctest/doctest.h>

                TEST_CASE("adds") {
                    SUBCASE("small") { CHECK(1 + 1 == 2); }
                    SUBCASE("large") { CHECK(1000 + 1000 == 2000); }
                }

                TEST_CASE("Adds") { CHECK(2 + 2 == 4); }

                TEST_SUITE("odd") {
                    TEST_CASE("a \"quoted\", name\\with *stars* in it") { CHECK(true); }
                    TEST_CASE("asserts nothing") {}
                }

                TEST_CASE_TEMPLATE("sizes", T, int, char) { CHECK(sizeof(T) > 0); }

                TEST_CASE("is skipped" * doctest::skip()) { FAIL("it ran"); }

                TEST_CASE("fails") { CHECK(1 == 2); }
                """),
        ],
        Units = ["Adds", "a \"quoted\", name\\with *stars* in it", "adds", "asserts nothing", "fails", "sizes<char>", "sizes<int>"],
        Reports = ["Adds", "a \"quoted\", name\\with *stars* in it", "adds", "asserts nothing", "fails", "sizes<char>", "sizes<int>"],
    };

    /// <summary>Boost.Test's: a case of the master suite and one of the same name in a suite, a name Boost changes, a data test, a template's, a case that is disabled, which no run of it runs, and one that fails.</summary>
    public static ShardProject Boost { get; } = new()
    {
        Files =
        [
            ("CMakeLists.txt", OfHeaders("boost/test/included/unit_test.hpp", BoostVariable)),
            ("units.cpp", """
                #define BOOST_TEST_MODULE units
                #include <boost/test/included/unit_test.hpp>
                #include <boost/test/data/monomorphic.hpp>
                #include <boost/test/data/test_case.hpp>

                #include <tuple>

                BOOST_AUTO_TEST_CASE(adds) { BOOST_TEST(1 + 1 == 2); }

                BOOST_AUTO_TEST_SUITE(cart)

                BOOST_AUTO_TEST_CASE(adds) { BOOST_TEST(2 + 2 == 4); }

                BOOST_DATA_TEST_CASE(prices, boost::unit_test::data::make({ 3, 5 }), price) { BOOST_TEST(price > 0); }

                using Sizes = std::tuple<int, char>;

                BOOST_AUTO_TEST_CASE_TEMPLATE(sizes, T, Sizes) { BOOST_TEST(sizeof(T) > 0u); }

                BOOST_AUTO_TEST_CASE(is_disabled, *boost::unit_test::disabled()) { BOOST_FAIL("it ran"); }

                BOOST_AUTO_TEST_SUITE_END()

                BOOST_AUTO_TEST_CASE(fails) { BOOST_TEST(1 == 2); }
                """),
        ],
        Units = ["adds", "cart/adds", "cart/prices/_0", "cart/prices/_1", "cart/sizes<char>", "cart/sizes<int>", "fails"],
        Reports = ["adds", "cart/adds", "cart/prices/_0", "cart/prices/_1", "cart/sizes<char>", "cart/sizes<int>", "fails"],
    };

    /// <summary>jest's: five files, two named alike in two directories, one of tests of rows, and one whose only test is skipped.</summary>
    public static ShardProject Jest { get; } = JavaScript("jest", """{ "name": "units", "private": true, "devDependencies": { "jest": "30.5.2" } }""");

    /// <summary>
    /// vitest's, of the same tests as jest's: of its five files, one path chooses two. Its npm reads peer dependencies as
    /// npm 6 did, by its own <c>.npmrc</c>, as its lock was made, so every npm command on it reads the tree alike: npm
    /// 11.0's resolution of vitest 4.1.12 stops in an error (arborist's <c>#loadPeerSet</c>) on a cycle of optional peers
    /// that leads back to vitest - vite's <c>@vitejs/devtools</c>, its <c>@vitejs/devtools-vitest</c>, and that one's
    /// <c>vitest</c> -, and no peer a package of it needs is left out so: the one such, vitest's <c>vite</c>, is a
    /// dependency of vitest too.
    /// </summary>
    public static ShardProject Vitest { get; } = JavaScript(
        "vitest",
        """{ "name": "units", "private": true, "devDependencies": { "vitest": "4.1.12" } }""",
        (".npmrc", "legacy-peer-deps=true"),
        ("vitest.config.mjs", "export default { test: { globals: true } };"));

    /// <summary>A project another needs, two projects of the same files, a test another file defines, and one marked to be skipped. None of them opens a browser.</summary>
    public static ShardProject Playwright { get; } = new()
    {
        Files =
        [
            ("package.json", """{ "name": "units", "private": true, "devDependencies": { "@playwright/test": "1.65.1" } }"""),
            ("playwright.config.js", """
                module.exports = {
                  testDir: 'e2e',
                  reporter: [['list'], ['json', { outputFile: 'whole.json' }]],
                  projects: [
                    { name: 'set up', testMatch: /ready\.setup\.js/ },
                    { name: 'web', dependencies: ['set up'] },
                    { name: 'phone' },
                  ],
                };
                """),
            ("e2e/ready.setup.js", """
                const { test } = require('@playwright/test');

                test('is ready', () => {});
                """),
            ("e2e/shared.js", """
                const { test } = require('@playwright/test');

                exports.shared = () => { test('is shared', () => {}); };
                """),
            ("e2e/a.spec.js", """
                const { test, expect } = require('@playwright/test');
                const { shared } = require('./shared');

                test('adds', () => { expect(1 + 1).toBe(2); });
                test.describe('menu', () => { test.skip('closes', () => {}); });
                shared();
                """),
            ("e2e/sub/b.spec.js", """
                const { test } = require('@playwright/test');
                const { shared } = require('../shared');

                test('signs in', () => {});
                shared();
                """),
        ],
        Units = ["[phone] › e2e/a.spec.js", "[phone] › e2e/sub/b.spec.js", "[web] › e2e/a.spec.js", "[web] › e2e/sub/b.spec.js"],
        Reports = ["adds", "adds", NeededByOthers, "is shared", "is shared", "is shared", "is shared", "menu > closes", "menu > closes", "signs in", "signs in"],
        Lock = ("playwright", NpmLock),
    };

    /// <summary>The one test of <see cref="Playwright"/> that each shard whose project needs it runs.</summary>
    public const string NeededByOthers = "is ready";

    /// <summary>Dart's: files of tests in two directories, one whose only test is skipped, and one another platform's alone.</summary>
    public static ShardProject Dart { get; } = DartTests(
        "dart",
        "package:test/test.dart",
        """
        name: units
        environment:
          sdk: ^3.0.0
        dev_dependencies:
          test: 1.31.1
        """);

    /// <summary>Flutter's, of the same tests as Dart's.</summary>
    public static ShardProject Flutter { get; } = DartTests(
        "flutter",
        "package:flutter_test/flutter_test.dart",
        """
        name: units
        environment:
          sdk: ^3.0.0
        dependencies:
          flutter:
            sdk: flutter
        dev_dependencies:
          flutter_test:
            sdk: flutter
        """);

    /// <summary>A class with a data provider, whose sets are named as an expression reads otherwise, and a skipped test; and three of no namespace, one named as another begins.</summary>
    public static ShardProject PhpUnit { get; } = new()
    {
        Files =
        [
            ("phpunit.xml", """
                <?xml version="1.0"?>
                <phpunit>
                  <testsuites>
                    <testsuite name="unit"><directory>tests</directory></testsuite>
                  </testsuites>
                </phpunit>
                """),
            ("tests/CartTest.php", """
                <?php
                namespace App\Tests;

                use PHPUnit\Framework\Attributes\DataProvider;
                use PHPUnit\Framework\TestCase;

                final class CartTest extends TestCase
                {
                    public static function amounts(): array { return ['one' => [1], 'a|b (c)' => [2]]; }

                    #[DataProvider('amounts')]
                    public function testAdds(int $amount): void { $this->assertGreaterThan(0, $amount); }

                    public function testWaits(): void { $this->markTestSkipped('not today'); }
                }
                """),
            ("tests/OrderTest.php", PhpClass("OrderTest")),
            ("tests/StoreTest.php", PhpClass("StoreTest")),
            ("tests/StoreTestMoreTest.php", PhpClass("StoreTestMoreTest")),
        ],
        Units = ["App\\Tests\\CartTest", "OrderTest", "StoreTest", "StoreTestMoreTest"],
        Reports =
        [
            "App.Tests.CartTest.testAdds with data set \"a|b (c)\"", "App.Tests.CartTest.testAdds with data set \"one\"", "App.Tests.CartTest.testWaits",
            "OrderTest.testKeeps", "StoreTest.testKeeps", "StoreTestMoreTest.testKeeps",
        ],
    };

    /// <summary>
    /// pytest's: functions, classes of its own and of unittest's, parameters whose ids hold what a node id reads, two tests named alike in two directories, one skipped, one expected to fail and one that fails.
    /// Its whole run's report is asked for by its configuration, over which each shard's own is read.
    /// </summary>
    public static ShardProject Pytest { get; } = new()
    {
        Files =
        [
            ("pytest.ini", "[pytest]\naddopts = --junitxml=whole.xml"),
            ("tests/test_cart.py", """
                import unittest

                import pytest


                def test_adds():
                    assert 1 + 1 == 2


                @pytest.mark.parametrize("text", ["a b", "c[d]", "e:f", "g,h"])
                def test_holds(text):
                    assert text


                @pytest.mark.skip(reason="not today")
                def test_waits():
                    pass


                @pytest.mark.xfail
                def test_is_expected_to_fail():
                    assert False


                def test_fails():
                    assert 1 == 2


                class TestCart:
                    def test_adds(self):
                        assert 2 + 2 == 4


                class Kept(unittest.TestCase):
                    def test_is_kept(self):
                        self.assertTrue(True)
                """),
            ("tests/sub/test_more.py", """
                def test_adds():
                    assert 3 + 3 == 6
                """),
        ],
        Units =
        [
            "tests/sub/test_more.py::test_adds", "tests/test_cart.py::Kept::test_is_kept", "tests/test_cart.py::TestCart::test_adds", "tests/test_cart.py::test_adds",
            "tests/test_cart.py::test_fails", "tests/test_cart.py::test_holds[a b]", "tests/test_cart.py::test_holds[c[d]]", "tests/test_cart.py::test_holds[e:f]",
            "tests/test_cart.py::test_holds[g,h]", "tests/test_cart.py::test_is_expected_to_fail", "tests/test_cart.py::test_waits",
        ],
        Reports =
        [
            "tests.sub.test_more.test_adds", "tests.test_cart.Kept.test_is_kept", "tests.test_cart.TestCart.test_adds", "tests.test_cart.test_adds",
            "tests.test_cart.test_fails", "tests.test_cart.test_holds[a b]", "tests.test_cart.test_holds[c[d]]", "tests.test_cart.test_holds[e:f]",
            "tests.test_cart.test_holds[g,h]", "tests.test_cart.test_is_expected_to_fail", "tests.test_cart.test_waits",
        ],
    };

    /// <summary>unittest's: a class another of another module is built on, one whose fixture skips it, a test of subtests, one skipped, one expected to fail and one that fails.</summary>
    public static ShardProject Unittest { get; } = new()
    {
        Files =
        [
            ("tests/__init__.py", string.Empty),
            ("tests/test_cart.py", """
                import unittest


                class CartTest(unittest.TestCase):
                    def test_adds(self):
                        self.assertEqual(2, 1 + 1)

                    def test_holds(self):
                        for text in ["a b", "c.d"]:
                            with self.subTest(text=text):
                                self.assertTrue(text)

                    @unittest.skip("not today")
                    def test_waits(self):
                        pass

                    @unittest.expectedFailure
                    def test_is_expected_to_fail(self):
                        self.assertEqual(1, 2)


                class Fails(unittest.TestCase):
                    def test_fails(self):
                        self.assertEqual(1, 2)


                class Closed(unittest.TestCase):
                    @classmethod
                    def setUpClass(cls):
                        raise unittest.SkipTest("closed")

                    def test_opens(self):
                        pass
                """),
            ("tests/sub/__init__.py", string.Empty),
            ("tests/sub/test_more.py", """
                from tests import test_cart


                class MoreTest(test_cart.CartTest):
                    def test_keeps(self):
                        self.assertTrue(True)
                """),
        ],
        Units = UnittestIds,
        Reports = UnittestIds,
    };

    /// <summary>What <see cref="Unittest"/>'s tests are named, listed and reported alike.</summary>
    private static IReadOnlyList<string> UnittestIds =>
    [
        "tests.sub.test_more.MoreTest.test_adds", "tests.sub.test_more.MoreTest.test_holds", "tests.sub.test_more.MoreTest.test_is_expected_to_fail",
        "tests.sub.test_more.MoreTest.test_keeps", "tests.sub.test_more.MoreTest.test_waits", "tests.test_cart.CartTest.test_adds", "tests.test_cart.CartTest.test_holds",
        "tests.test_cart.CartTest.test_is_expected_to_fail", "tests.test_cart.CartTest.test_waits", "tests.test_cart.Closed.test_opens", "tests.test_cart.Fails.test_fails",
    ];

    /// <summary>
    /// Mocha's: suites in one another, a title that holds what a regular expression reads as its own, one full title two files share, a test marked to be skipped, one that skips itself, and one that fails.
    /// </summary>
    public static ShardProject Mocha { get; } = new()
    {
        Lock = ("mocha", NpmLock),
        Files =
        [
            ("package.json", """{ "name": "units", "private": true, "devDependencies": { "mocha": "12.0.3" } }"""),
            ("test/cart.test.js", """
                const assert = require('node:assert');

                describe('cart', () => {
                  it('adds', () => { assert.equal(1 + 1, 2); });
                  it('holds a|b (c) $', () => {});
                  it.skip('waits', () => {});
                  it('skips itself', function () { this.skip(); });
                  it('fails', () => { assert.equal(1, 2); });
                  describe('when empty', () => { it('adds', () => {}); });
                });
                """),
            ("test/sub/more.test.js", """
                it('adds', () => {});

                describe('cart', () => { it('adds', () => {}); });
                """),
        ],
        Units = ["adds", "cart adds", "cart fails", "cart holds a|b (c) $", "cart skips itself", "cart waits", "cart when empty adds"],
        Reports = ["adds", "cart adds", "cart adds", "cart fails", "cart holds a|b (c) $", "cart skips itself", "cart waits", "cart when empty adds"],
    };

    /// <summary>Jasmine's, of the same tests as Mocha's, one of the suite cart named as one of no suite is, for Jasmine takes no two suites of one name: its configuration names its files.</summary>
    public static ShardProject Jasmine { get; } = new()
    {
        Lock = ("jasmine", NpmLock),
        Files =
        [
            ("package.json", """{ "name": "units", "private": true, "devDependencies": { "jasmine": "7.0.0" } }"""),
            ("spec/support/jasmine.json", """{ "spec_dir": "spec", "spec_files": ["**/*.spec.js"], "random": true }"""),
            ("spec/cart.spec.js", """
                describe('cart', () => {
                  it('adds', () => { expect(1 + 1).toBe(2); });
                  it('holds a|b (c) $', () => { expect(1).toBe(1); });
                  xit('waits', () => {});
                  it('skips itself', () => { pending('not today'); });
                  it('fails', () => { expect(1).toBe(2); });
                  describe('when empty', () => { it('adds', () => { expect(0).toBe(0); }); });
                });
                """),
            ("spec/sub/more.spec.js", """
                it('adds', () => { expect(3 + 3).toBe(6); });

                it('cart adds', () => { expect(4 + 4).toBe(8); });
                """),
        ],
        Units = ["adds", "cart adds", "cart fails", "cart holds a|b (c) $", "cart skips itself", "cart waits", "cart when empty adds"],
        Reports = ["adds", "cart adds", "cart adds", "cart fails", "cart holds a|b (c) $", "cart skips itself", "cart waits", "cart when empty adds"],
    };

    /// <summary>
    /// The tests of Node's own runner, which needs no package: files it finds by their names and by a directory's, one whose name its patterns would read as more than itself, one whose only test is skipped, and one
    /// with a test that fails.
    /// </summary>
    public static ShardProject Node { get; } = new()
    {
        Files =
        [
            ("a.test.js", """
                const { test, describe, it } = require('node:test');
                const assert = require('node:assert');

                test('adds', () => { assert.equal(1 + 1, 2); });
                describe('rows', () => {
                  for (const row of ['a|b', 'c & d']) { it(`holds ${row}`, () => {}); }
                });
                """),
            ("b.test.mjs", "import { test } from 'node:test';\n\ntest('waits', { skip: 'not today' }, () => {});"),
            ("sub/[c].test.js", "require('node:test').test('multiplies', () => {});"),
            ("sub/a.test.js", "require('node:test').test('adds', () => {});"),
            ("test/fails.js", "require('node:test').test('fails', () => { throw new Error('it failed'); });"),
            ("helper.js", "throw new Error('no test of Node\'s');"),
        ],
        Units = ["a.test.js", "b.test.mjs", "sub/[c].test.js", "sub/a.test.js", "test/fails.js"],
        Reports = ["adds", "adds", "fails", "multiplies", "rows > holds a|b", "rows > holds c & d", "waits"],
    };

    /// <summary>Pest's: files of closures in two directories, one of them of tests of data sets and of a suite, one whose only test is skipped, one with a test that fails, and a class of PHPUnit's beside them.</summary>
    public static ShardProject Pest { get; } = new()
    {
        Lock = ("pest", "composer.lock"),
        Files =
        [
            ("composer.json", ShardFixtures.Text("pest", "composer.json").TrimEnd()),
            ("phpunit.xml", """
                <?xml version="1.0"?>
                <phpunit bootstrap="vendor/autoload.php">
                  <testsuites>
                    <testsuite name="unit"><directory>tests</directory></testsuite>
                  </testsuites>
                  <logging><junit outputFile="whole.xml"/></logging>
                </phpunit>
                """),
            ("tests/CartTest.php", """
                <?php

                it('adds', function () { expect(1 + 1)->toBe(2); });

                it('holds a|b (c)', function (string $text) { expect($text)->not->toBeEmpty(); })->with(['one' => 'a', 'c & d' => 'b']);

                describe('when empty', function () { it('adds', function () { expect(0)->toBe(0); }); });
                """),
            ("tests/FailsTest.php", "<?php\n\ntest('fails', function () { expect(1)->toBe(2); });"),
            ("tests/Unit/CartTest.php", "<?php\n\nit('adds', function () { expect(2 + 2)->toBe(4); });"),
            ("tests/WaitsTest.php", "<?php\n\nit('waits', function () {})->skip('not today');"),
            ("tests/StoreTest.php", PhpClass("StoreTest")),
        ],
        Units = ["P\\Tests\\CartTest", "P\\Tests\\FailsTest", "P\\Tests\\Unit\\CartTest", "P\\Tests\\WaitsTest", "StoreTest"],
        Reports =
        [
            "StoreTest.Keeps", "Tests.CartTest.`when empty` → it adds", "Tests.CartTest.it adds", "Tests.CartTest.it holds a|b (c) with data set \"dataset \"c & d\"\"",
            "Tests.CartTest.it holds a|b (c) with data set \"dataset \"one\"\"", "Tests.FailsTest.fails", "Tests.Unit.CartTest.it adds", "Tests.WaitsTest.it waits",
        ],
    };

    private static string OfHeaders(string header, string variable)
        => CMakeOfHeaders.Replace("@header@", header, StringComparison.Ordinal).Replace("@variable@", variable, StringComparison.Ordinal);

    private static string Linking(string package, string target)
        => CMake.Replace("@package@", package, StringComparison.Ordinal).Replace("@target@", target, StringComparison.Ordinal);

    /// <summary>The name of npm's lock (<see cref="ShardProject.Lock"/>).</summary>
    private const string NpmLock = "package-lock.json";

    private static ShardProject JavaScript(string captures, string package, params IReadOnlyList<(string Path, string Text)> more)
        => new()
        {
            Lock = (captures, NpmLock),
            Files =
            [
                ("package.json", package),
                .. more,
                ("a.test.js", JavaScriptAdds),
                ("b.test.js", "test.skip('waits', () => {});"),
                ("c.test.js", "test('multiplies', () => { expect(2 * 3).toBe(6); });"),
                ("d.test.js", "test('subtracts', () => { expect(3 - 1).toBe(2); });"),
                ("sub/a.test.js", "test('adds', () => { expect(2 + 2).toBe(4); });"),
            ],
            Units = ["a.test.js", "b.test.js", "c.test.js", "d.test.js", "sub/a.test.js"],
            Reports = ["adds", "adds", "multiplies", "rows holds a|b", "rows holds c & d", "subtracts", "waits"],
        };

    private static ShardProject DartTests(string captures, string package, string pubspec)
        => new()
        {
            Lock = (captures, "pubspec.lock"),
            Files =
            [
                ("pubspec.yaml", pubspec),
                ("test/a_test.dart", $$"""
                    import '{{package}}';

                    void main() {
                      test('adds', () => expect(1 + 1, 2));
                      group('rows', () {
                        for (final row in ['a|b', 'c & d']) {
                          test('holds $row', () => expect(row, isNotEmpty));
                        }
                      });
                    }
                    """),
                ("test/c_test.dart", $$"""
                    import '{{package}}';

                    void main() {
                      test('multiplies', () => expect(2 * 3, 6));
                    }
                    """),
                ("test/quiet_test.dart", $$"""
                    import '{{package}}';

                    void main() {
                      test('waits', () {}, skip: 'not today');
                    }
                    """),
                ("test/browser_test.dart", $$"""
                    @TestOn('browser')
                    library;

                    import '{{package}}';

                    void main() {
                      test('never runs here', () => fail('it ran'));
                    }
                    """),
                ("test/sub/b_test.dart", $$"""
                    import '{{package}}';

                    void main() {
                      test('adds', () => expect(2 + 2, 4));
                    }
                    """),
            ],
            Units = ["test/a_test.dart", "test/c_test.dart", "test/quiet_test.dart", "test/sub/b_test.dart"],
            Reports = ["adds", "adds", "multiplies", "rows holds a|b", "rows holds c & d", "waits"],
        };

    private static string PhpClass(string name)
        => $$"""
            <?php

            use PHPUnit\Framework\TestCase;

            final class {{name}} extends TestCase
            {
                public function testKeeps(): void { $this->assertTrue(true); }
            }
            """;
}
