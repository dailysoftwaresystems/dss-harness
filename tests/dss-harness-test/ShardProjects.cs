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
    public const string Ignored = "node_modules/\ntest-results/\nwhole.json\n.dart_tool/\nbuild/\n.phpunit.cache/\n.phpunit.result.cache\npackage-lock.json\npubspec.lock\n";

    /// <summary>Its files, each by its path from the project's directory.</summary>
    public required IReadOnlyList<(string Path, string Text)> Files { get; init; }

    /// <summary>The units it is listed as, in order.</summary>
    public required IReadOnlyList<string> Units { get; init; }

    /// <summary>Every test the reports of its whole run name, each as often as they do, in order.</summary>
    public required IReadOnlyList<string> Reports { get; init; }

    /// <summary>Writes its files to <paramref name="directory"/>.</summary>
    /// <param name="directory">Where they go.</param>
    public void WriteTo(TempDirectory directory)
    {
        foreach (var (path, text) in Files)
        {
            directory.WriteFile(path, text + "\n");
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

    private const string JavaScriptAdds = """
        test('adds', () => { expect(1 + 1).toBe(2); });

        describe('rows', () => {
          test.each(['a|b', 'c & d'])('holds %s', text => { expect(text.length).toBeGreaterThan(0); });
        });
        """;

    /// <summary>A disabled, a skipped, two typed and two parameterised tests, one of whose values is printed as a listing's own marks are.</summary>
    public static ShardProject GoogleTest { get; } = new()
    {
        Files =
        [
            ("CMakeLists.txt", Linking("GTest", "GTest::gtest_main")),
            ("units.cpp", """
                #include <gtest/gtest.h>

                TEST(Math, Adds) { EXPECT_EQ(2, 1 + 1); }
                TEST(Math, DISABLED_Divides) { FAIL(); }
                TEST(Math, Skips) { GTEST_SKIP() << "not today"; }

                template <typename T> class Typed : public testing::Test {};
                using Types = testing::Types<int, char>;
                TYPED_TEST_SUITE(Typed, Types);
                TYPED_TEST(Typed, Holds) { EXPECT_EQ(TypeParam(), TypeParam()); }

                class ByValue : public testing::TestWithParam<const char*> {};
                TEST_P(ByValue, Holds) { EXPECT_NE(nullptr, GetParam()); }
                INSTANTIATE_TEST_SUITE_P(Some, ByValue, testing::Values("a:b", "c  # GetParam() = d"));
                """),
        ],
        Units = ["Math.Adds", "Math.DISABLED_Divides", "Math.Skips", "Some/ByValue.Holds/0", "Some/ByValue.Holds/1", "Typed/0.Holds", "Typed/1.Holds"],
        Reports = ["Math.Adds", "Math.DISABLED_Divides", "Math.Skips", "Some/ByValue.Holds/0", "Some/ByValue.Holds/1", "Typed/0.Holds", "Typed/1.Holds"],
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

    /// <summary>jest's: five files, two named alike in two directories, one of tests of rows, and one whose only test is skipped.</summary>
    public static ShardProject Jest { get; } = JavaScript("""{ "private": true, "devDependencies": { "jest": "30.5.2" } }""");

    /// <summary>vitest's, of the same tests as jest's: of its five files, one path chooses two.</summary>
    public static ShardProject Vitest { get; } = JavaScript(
        """{ "private": true, "devDependencies": { "vitest": "4.1.12" } }""",
        ("vitest.config.mjs", "export default { test: { globals: true } };"));

    /// <summary>A project another needs, two projects of the same files, a test another file defines, and one marked to be skipped. None of them opens a browser.</summary>
    public static ShardProject Playwright { get; } = new()
    {
        Files =
        [
            ("package.json", """{ "private": true, "devDependencies": { "@playwright/test": "1.65.1" } }"""),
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
    };

    /// <summary>The one test of <see cref="Playwright"/> that each shard whose project needs it runs.</summary>
    public const string NeededByOthers = "is ready";

    /// <summary>Dart's: files of tests in two directories, one whose only test is skipped, and one another platform's alone.</summary>
    public static ShardProject Dart { get; } = DartTests(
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

    private static string Linking(string package, string target)
        => CMake.Replace("@package@", package, StringComparison.Ordinal).Replace("@target@", target, StringComparison.Ordinal);

    private static ShardProject JavaScript(string package, params IReadOnlyList<(string Path, string Text)> more)
        => new()
        {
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

    private static ShardProject DartTests(string package, string pubspec)
        => new()
        {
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
