using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// The tests of each framework of C++ a change comes to, over the links clang bound: what a test's body calls, the fixture it
/// makes, the suite it is in and what gives it its cases, and never a test that only writes a name alike.
/// </summary>
public sealed class ClangFrameworkTests
{
    private const string Code = "#pragma once\nint add(int);\nint fill();\nint lowest();\nnamespace other { int add(int); int lowest(); }\n";

    /// <summary>One file of each framework: a plain test, one of a fixture, and, in a namespace of its own, one that calls what is named alike.</summary>
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["googletest"] = """
            #include <gtest/gtest.h>
            #include "../code.h"
            TEST(Plain, Adds) { EXPECT_EQ(1, add(1)); }
            struct Filled : testing::Test { void SetUp() override { fill(); } int size; };
            TEST_F(Filled, Holds) { size = 1; }
            TEST(Alike, Adds) { EXPECT_EQ(1, other::add(1)); }
            """,
        ["catch2"] = """
            #include <catch2/catch_test_macros.hpp>
            #include "../code.h"
            TEST_CASE("Plain.Adds") { REQUIRE(add(1) == 1); }
            struct Filled { Filled() { fill(); } int size; };
            TEST_CASE_METHOD(Filled, "Filled.Holds") { size = 1; }
            TEST_CASE("Alike.Adds") { REQUIRE(other::add(1) == 1); }
            """,
        ["doctest"] = """
            #include <doctest.h>
            #include "../code.h"
            TEST_CASE("Plain.Adds") { CHECK(add(1) == 1); }
            struct Filled { Filled() { fill(); } int size; };
            TEST_CASE_FIXTURE(Filled, "Filled.Holds") { size = 1; }
            TEST_CASE("Alike.Adds") { CHECK(other::add(1) == 1); }
            """,
        ["boost"] = """
            #define BOOST_TEST_MODULE code
            #include <boost/test/unit_test.hpp>
            #include "../code.h"
            BOOST_AUTO_TEST_CASE(Adds) { BOOST_TEST(add(1) == 1); }
            struct Filled { void setup() { fill(); } int size; };
            BOOST_FIXTURE_TEST_CASE(Holds, Filled) { size = 1; }
            BOOST_AUTO_TEST_SUITE(Alike)
            BOOST_AUTO_TEST_CASE(AlikeAdds) { BOOST_TEST(other::add(1) == 1); }
            BOOST_AUTO_TEST_SUITE_END()
            """,
    };

    private static IReadOnlyList<string> Tests(AffectedTree tree, string path, string id)
        => tree.Queries.PartsOf(id).Count == 0 ? throw new ArgumentException($"'{id}' names no declaration of the tree", nameof(id))
            : [.. tree.Affected(path, id).Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name.Trim('"')).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>A function a test calls chooses it, and one a fixture runs around a test, that test; one of a name alike chooses neither.</summary>
    [Theory]
    [InlineData("googletest", "Plain.Adds", "Filled.Holds")]
    [InlineData("catch2", "Plain.Adds", "Filled.Holds")]
    [InlineData("doctest", "Plain.Adds", "Filled.Holds")]
    [InlineData("boost", "Adds", "Holds")]
    public void AChange_ChoosesTheTestThatCallsIt_AndTheOneWhoseFixtureDoes(string framework, string plain, string filled)
    {
        var tree = AffectedTree.Of(("code.h", Code), ("tests/test.cpp", Files[framework]));

        Assert.Equal([plain], Tests(tree, "code.h", "cpp:add(int)"));
        Assert.Equal([filled], Tests(tree, "code.h", "cpp:fill()"));
    }

    /// <summary>
    /// What gives a suite of GoogleTest's its cases chooses that suite's tests, in whatever file they stand, by the suite clang
    /// says both are of: by values, by types, and by types given elsewhere - and none of another suite's.
    /// </summary>
    [Fact]
    public void WhatGivesASuiteItsCases_ChoosesItsTestsAlone()
    {
        var tree = AffectedTree.Of(
            ("code.h", Code),
            ("tests/suites.h", """
                #pragma once
                #include <gtest/gtest.h>
                #include "../code.h"
                struct Price : testing::TestWithParam<int> {};
                struct PriceOther : testing::TestWithParam<int> {};
                template <typename T> struct Sized : testing::Test {};
                TYPED_TEST_SUITE_P(Sized);
                TYPED_TEST_P(Sized, Grows) { TypeParam value; (void)value; }
                REGISTER_TYPED_TEST_SUITE_P(Sized, Grows);
                """),
            ("tests/price.cpp", "#include \"suites.h\"\nTEST_P(Price, IsPositive) { add(GetParam()); }\nTEST_P(PriceOther, IsNegative) { add(GetParam()); }\n"),
            ("tests/given.cpp", """
                #include "suites.h"
                INSTANTIATE_TEST_SUITE_P(Low, Price, testing::Values(lowest(), 2));
                INSTANTIATE_TEST_SUITE_P(Low, PriceOther, testing::Values(other::lowest()));
                struct Item { Item() { fill(); } };
                INSTANTIATE_TYPED_TEST_SUITE_P(Mine, Sized, testing::Types<Item>);
                """));

        Assert.Equal(["Price.IsPositive"], Tests(tree, "code.h", "cpp:lowest()"));
        Assert.Equal(["PriceOther.IsNegative"], Tests(tree, "code.h", "cpp:other.lowest()"));
        Assert.Equal(["Sized.Grows"], Tests(tree, "code.h", "cpp:fill()"));
    }

    /// <summary>
    /// The tests a list of the project's own has a macro write, once for each thing it holds, are chosen by what they call and by what the list or that macro says, wherever the list
    /// is defined; and what calls a like list for something else is no test.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATestAListHasAMacroWrite_IsChosenByWhatItCalls(bool isOfAHeader)
    {
        const string List = "#define SIZES(X) X(Small, 1) X(Large, 2)\n";
        var tree = AffectedTree.Of(
            ("code.hpp", "#pragma once\nint low(int);\nint high(int);\n" + (isOfAHeader ? List : string.Empty)),
            ("tests/test.cpp", "#include <gtest/gtest.h>\n#include \"../code.hpp\"\n" + (isOfAHeader ? string.Empty : List) + """
                #define SIZE_TEST(name, value) TEST(Sizes, name) { EXPECT_EQ(value, low(value)); }
                SIZES(SIZE_TEST)
                #define SIZE_OF(name, value) int of_##name() { return high(value); }
                SIZES(SIZE_OF)
                TEST(Alone, Holds) { EXPECT_EQ(1, 1); }
                TEST(Alone, Calls) { EXPECT_EQ(1, of_Small()); }
                """));

        Assert.Equal(["SIZES(SIZE_TEST)"], Tests(tree, "code.hpp", "cpp:low(int)"));
        Assert.Equal(["Alone.Calls"], Tests(tree, "code.hpp", "cpp:high(int)"));
    }

    /// <summary>
    /// The tests a macro alone on its line writes, and those a list writes by a macro another file defines, are chosen by what they call, whatever follows them and
    /// whichever file defines the list and the macro; and what stands beside them is read as ever.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATestAMacroAloneWrites_AndOneAListOfAnotherFileWrites_AreChosenByWhatTheyCall(bool isOfAHeader)
    {
        const string Lists = """
            #define ONE(name, call) TEST(Made, name) { EXPECT_EQ(1, call(1)); }
            #define BOTH ONE(First, low) ONE(Second, low)
            #define LAST ONE(Third, last)
            #define MIDDLE ONE(Fourth, middle)
            #define SIZES(X) X(Small, 1) X(Large, 2)
            #define SIZE_TEST(name, value) TEST(Sizes, name) { EXPECT_EQ(value, high(value)); }

            """;
        var tree = AffectedTree.Of(
            ("code.hpp", "#pragma once\nint low(int);\nint high(int);\nint last(int);\nint middle(int);\nint other(int);\n"),
            ("tests/lists.hpp", "#pragma once\n#include <gtest/gtest.h>\n" + (isOfAHeader ? Lists : string.Empty)),
            ("tests/test.cpp", "#include \"lists.hpp\"\n#include \"../code.hpp\"\n" + (isOfAHeader ? string.Empty : Lists) + """
                BOTH
                TEST(Alone, Holds) { EXPECT_EQ(1, other(1)); }
                MIDDLE
                int twice(int n) { return 2 * n; }
                SIZES(SIZE_TEST)
                LAST
                """));

        Assert.Equal(["BOTH"], Tests(tree, "code.hpp", "cpp:low(int)"));
        Assert.Equal(["Alone.Holds"], Tests(tree, "code.hpp", "cpp:other(int)"));
        Assert.Equal(["SIZES(SIZE_TEST)"], Tests(tree, "code.hpp", "cpp:high(int)"));
        Assert.Equal(["MIDDLE"], Tests(tree, "code.hpp", "cpp:middle(int)"));
        Assert.Equal(["LAST"], Tests(tree, "code.hpp", "cpp:last(int)"));
    }

    /// <summary>
    /// A function in capitals under its type in capitals, as firmware and Windows' code write one, is a function and no use of a list: a change of its body, or of what that calls,
    /// chooses the tests that call it by the header's declaration.
    /// </summary>
    [Fact]
    public void AFunctionInCapitalsUnderItsType_IsAFunction_WhoseBodyChoosesItsTests()
    {
        var tree = AffectedTree.Of(
            ("crc.hpp", "#pragma once\ntypedef unsigned int UINT32;\ntypedef unsigned char BYTE;\nUINT32\nCRC32(const BYTE* data, int size);\nUINT32\nSEED();\nUINT32\nPOLY(UINT32);\nint spun(int);\n"),
            ("crc.cpp", """
                #include "crc.hpp"
                int spun(int x) { return x; }
                UINT32
                CRC32(const BYTE* data, int size)
                {
                    return spun(size);
                }
                UINT32
                SEED()
                {
                    return 1;
                }
                UINT32
                POLY(UINT32 of)
                {
                    return of;
                }
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../crc.hpp"
                TEST(Crc, IsOfNothing) { EXPECT_EQ(0, CRC32(nullptr, 0)); }
                TEST(Crc, Begins) { EXPECT_EQ(1, SEED()); }
                TEST(Crc, Turns) { EXPECT_EQ(1, POLY(1)); }
                """));

        Assert.Equal(["Crc.IsOfNothing"], Tests(tree, "crc.cpp", "cpp:CRC32(const BYTE*,int)"));
        Assert.Equal(["Crc.IsOfNothing"], Tests(tree, "crc.cpp", "cpp:spun(int)"));
        Assert.Equal(["Crc.Begins"], Tests(tree, "crc.cpp", "cpp:SEED()"));
        Assert.Equal(["Crc.Turns"], Tests(tree, "crc.cpp", "cpp:POLY(UINT32)"));
    }

    /// <summary>A test of a framework is read whatever name stands alone before it, under a condition or not, in capitals or not, one or several.</summary>
    [Theory]
    [InlineData("ALL_CASES\n", true)]
    [InlineData("all_cases\n", false)]
    [InlineData("all_cases\n", true)]
    [InlineData("all_cases more_cases\nALL_CASES\n", false)]
    [InlineData("all_cases ", false)]
    public void ATestAfterAListThatIsNotSeen_IsATestStill(string before, bool isConditional)
    {
        const string Lists = "#pragma once\n#include <gtest/gtest.h>\n#define CASE(name) TEST(Listed, name) { EXPECT_EQ(1, 1); }\n#define ALL_CASES CASE(A)\n#define all_cases CASE(B)\n#define more_cases CASE(C)\n";
        var tree = AffectedTree.Of(
            ("code.hpp", "#pragma once\nint other(int);\n"), ("tests/lists.hpp", Lists),
            ("tests/test.cpp", $"#include \"lists.hpp\"\n#include \"../code.hpp\"\n#define HAS_LISTS\n{(isConditional ? "#ifdef HAS_LISTS\n" : string.Empty)}{before}TEST(Alone, Holds) {{ EXPECT_EQ(1, other(1)); }}\n{(isConditional ? "#endif\n" : string.Empty)}"));

        Assert.Equal(["Alone.Holds"], Tests(tree, "code.hpp", "cpp:other(int)"));
    }

    /// <summary>
    /// A project's own test macro, of another file, is a test after another file's list, or several, in capitals: parentheses that hold names alone are no function's. Those that hold names in capitals
    /// alone may be: a function under its type that gives its parameter no name.
    /// </summary>
    [Theory]
    [InlineData("ALL_CASES\nMY_TEST(Cart, adds)")]
    [InlineData("ALL_CASES\nMORE_CASES\nMY_TEST(Cart, adds)")]
    [InlineData("ALL_CASES\nMY_TEST(CART, adds)")]
    public void ATestOfAnotherFilesMacroAfterAnotherFilesList_IsATestStill(string written)
    {
        var tree = AffectedTree.Of(
            ("code.hpp", "#pragma once\nint low(int);\nint other(int);\n"),
            ("tests/lists.hpp", "#pragma once\n#include <gtest/gtest.h>\n#include \"../code.hpp\"\n#define MY_TEST(suite, name) TEST(suite, name)\n#define CASE(name) TEST(Listed, name) { EXPECT_EQ(1, other(1)); }\n#define ALL_CASES CASE(A)\n#define MORE_CASES CASE(B)\n"),
            ("tests/test.cpp", $"#include \"lists.hpp\"\n{written} {{ EXPECT_EQ(1, low(1)); }}\n"));

        Assert.Equal([written.Split('\n')[^1]], Tests(tree, "code.hpp", "cpp:low(int)"));
        Assert.Equal(written.Split('\n')[..^1], Tests(tree, "code.hpp", "cpp:other(int)"));
    }

    /// <summary>A function in capitals under its type whose one parameter has no name, or is Windows' word for none, stays a function: a change of its body chooses what calls it.</summary>
    [Theory]
    [InlineData("DATA", "DATA()")]
    [InlineData("VOID", "")]
    public void AFunctionInCapitalsWhoseParameterHasNoName_IsAFunctionStill(string parameter, string given)
    {
        var tree = AffectedTree.Of(
            ("crc.hpp", $"#pragma once\n#define VOID void\ntypedef unsigned int UINT32;\nstruct DATA {{}};\nUINT32\nCRC32({parameter});\nint other(int);\n"),
            ("crc.cpp", $"#include \"crc.hpp\"\nUINT32\nCRC32({parameter})\n{{\n    return 1;\n}}\n"),
            ("tests/test.cpp", $"#include <gtest/gtest.h>\n#include \"../crc.hpp\"\nTEST(Crc, Is) {{ EXPECT_EQ(1, CRC32({given})); }}\nTEST(Crc, IsNot) {{ EXPECT_EQ(1, other(1)); }}\n"));

        Assert.Equal(["Crc.Is"], Tests(tree, "crc.cpp", $"cpp:CRC32({(parameter == "VOID" ? "VOID" : parameter)})"));
    }

    /// <summary>
    /// A function in capitals under its type whose one parameter has no name and a type not in capitals is read as a macro's use where its body stands, and clang says it is that function: a change of
    /// its body, or of what that calls, chooses the tests that call it by its header's declaration, and no other.
    /// </summary>
    [Theory]
    [InlineData("ONIDLE(Event)")]
    [InlineData("ONIDLE (Event)")]
    public void AFunctionReadAsAMacrosUse_IsTheFunctionClangSaysItIs(string written)
    {
        var tree = AffectedTree.Of(
            ("events.hpp", $"#pragma once\ntypedef int BOOL;\nstruct Event {{}};\nBOOL\n{written};\nint low(int);\nint other(int);\n"),
            ("events.cpp", $"#include \"events.hpp\"\nint low(int x) {{ return x; }}\nint other(int x) {{ return x; }}\nBOOL\n{written}\n{{\n    return low(1);\n}}\n"),
            ("tests/test.cpp", "#include <gtest/gtest.h>\n#include \"../events.hpp\"\nTEST(Idle, Runs) { EXPECT_EQ(1, ONIDLE(Event())); }\nTEST(Idle, RunsNot) { EXPECT_EQ(1, other(1)); }\n"));

        Assert.Equal(["Idle.Runs"], Tests(tree, "events.cpp", "cpp:low(int)"));
        Assert.Equal(["Idle.Runs"], Tests(tree, "events.cpp", $"cpp:events.cpp:{written}"));
    }

    /// <summary>
    /// A constructor and a destructor whose bodies stand in a source, as most classes write them, are run by what makes a value of their class: a change of what either
    /// calls chooses that class's tests, and none that calls something else the same source holds.
    /// </summary>
    [Fact]
    public void AChangeOfWhatAConstructorOfASourceCalls_ChoosesNoTestOfThatSourcesOthers()
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", "#pragma once\nint opened();\nint closed();\nstruct Cart {\n  Cart();\n  ~Cart();\n};\nint tax(int);\n"),
            ("cart.cpp", "#include \"cart.hpp\"\nint opened() { return 1; }\nint closed() { return 1; }\nCart::Cart() { opened(); }\nCart::~Cart() { closed(); }\nint tax(int x) { return x; }\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                TEST(Cart, IsMade) { Cart cart; }
                TEST(Tax, IsTaken) { EXPECT_EQ(1, tax(1)); }
                """));

        Assert.Equal(["Cart.IsMade"], Tests(tree, "cart.cpp", "cpp:opened()"));
        Assert.Equal(["Cart.IsMade"], Tests(tree, "cart.cpp", "cpp:closed()"));
        Assert.Equal(["Cart.IsMade"], Tests(tree, "cart.cpp", "cpp:Cart.Cart()"));
        Assert.Equal(["Tax.IsTaken"], Tests(tree, "cart.cpp", "cpp:tax(int)"));
    }

    /// <summary>
    /// A change of a template, or of what its member does, chooses the test that uses what is made of it, and not the one that uses a specialization code
    /// writes, which holds nothing of it; and the other way.
    /// </summary>
    [Fact]
    public void AChangeOfATemplate_ChoosesNoTestOfItsSpecialization()
    {
        var tree = AffectedTree.Of(
            ("hash.hpp", "#pragma once\ntemplate <class T> struct Hash {\n  int of(T) { return 1; }\n};\ntemplate <> struct Hash<char> {\n  int written(char) { return 2; }\n};\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../hash.hpp"
                TEST(Any, Hashes) { Hash<int> hash; EXPECT_EQ(1, hash.of(1)); }
                TEST(Char, Hashes) { Hash<char> hash; EXPECT_EQ(2, hash.written('a')); }
                """));

        Assert.Equal(["Any.Hashes"], Tests(tree, "hash.hpp", "cpp:Hash.of(T)"));
        Assert.Equal(["Char.Hashes"], Tests(tree, "hash.hpp", "cpp:Hash.written(char)"));
        Assert.Equal(["Any.Hashes"], Tests(tree, "hash.hpp", "cpp:Hash"));
        Assert.Equal(["Char.Hashes"], Tests(tree, "hash.hpp", "cpp:Hash~2"));
    }

    /// <summary>
    /// Two values of a type of the repository's own compared by a framework's macro are compared in a template of the framework's: a change of the type's
    /// operator chooses the test that compares it, and none that compares a value of another type by the same template or only makes one.
    /// </summary>
    [Theory]
    [InlineData("gtest/gtest.h", "TEST(Same, Carts) { Cart a{1}, b{1}; EXPECT_EQ(a, b); }\nTEST(Same, Coins) { Coin a{1}, b{1}; EXPECT_EQ(a, b); }\nTEST(Same, Numbers) { EXPECT_EQ(1, 1); }\nTEST(Same, Made) { Cart cart{1}; Coin coin{1}; EXPECT_EQ(1, cart.size); }")]
    [InlineData("catch2/catch_test_macros.hpp", "TEST_CASE(\"Same.Carts\") { Cart a{1}, b{1}; REQUIRE(a == b); }\nTEST_CASE(\"Same.Coins\") { Coin a{1}, b{1}; REQUIRE(a == b); }\nTEST_CASE(\"Same.Numbers\") { REQUIRE(1 == 1); }")]
    [InlineData("doctest.h", "TEST_CASE(\"Same.Carts\") { Cart a{1}, b{1}; CHECK(a == b); }\nTEST_CASE(\"Same.Coins\") { Coin a{1}, b{1}; CHECK(a == b); }\nTEST_CASE(\"Same.Numbers\") { CHECK(1 == 1); }")]
    [InlineData("boost/test/unit_test.hpp", "BOOST_AUTO_TEST_SUITE(Same)\nBOOST_AUTO_TEST_CASE(Carts) { Cart a{1}, b{1}; BOOST_TEST(a == b); }\nBOOST_AUTO_TEST_CASE(Coins) { Coin a{1}, b{1}; BOOST_TEST(a == b); }\nBOOST_AUTO_TEST_CASE(Numbers) { BOOST_TEST(1 == 1); }\nBOOST_AUTO_TEST_SUITE_END()")]
    public void AChangeOfATypesOperator_ChoosesTheTestThatComparesIt(string header, string tests)
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                struct Cart {
                  int size;
                  bool operator==(const Cart& other) const { return size == other.size; }
                };
                struct Coin {
                  int size;
                  bool operator==(const Coin& other) const { return size == other.size; }
                };
                """),
            ("tests/test.cpp", $"#define BOOST_TEST_MODULE cart\n#include <{header}>\n#include \"../cart.hpp\"\n{tests}\n"));

        Assert.Equal(["Carts"], Tests(tree, "cart.hpp", "cpp:Cart.operator==(const Cart&)const").Select(name => name.Split('.')[^1]));
        Assert.Equal(["Coins"], Tests(tree, "cart.hpp", "cpp:Coin.operator==(const Coin&)const").Select(name => name.Split('.')[^1]));
    }

    /// <summary>
    /// What a framework prints a value by where a comparison fails is run by the test too, and what the types a typed test is given run is run by it, though the
    /// framework makes that test and calls its body through what it overrides.
    /// </summary>
    [Fact]
    public void WhatAFrameworkPrintsBy_AndWhatATypedTestsTypesRun_ChooseTheirTests()
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                #include <gtest/gtest.h>
                struct Cart {
                  bool operator==(const Cart&) const { return true; }
                };
                inline testing::Out& operator<<(testing::Out& out, const Cart&) { return out; }
                struct Coin {
                  bool operator==(const Coin&) const { return true; }
                };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                TEST(Same, Carts) { Cart a, b; EXPECT_EQ(a, b); }
                TEST(Same, Coins) { Coin a, b; EXPECT_EQ(a, b); }
                template <typename T> struct Typed : testing::Test {};
                using Kinds = testing::Types<Coin, int>;
                TYPED_TEST_SUITE(Typed, Kinds);
                TYPED_TEST(Typed, IsItself) { TypeParam a{}, b{}; EXPECT_EQ(a, b); }
                """));

        Assert.Equal(["Same.Carts"], Tests(tree, "cart.hpp", "cpp:operator<<(testing::Out&,const Cart&)"));
        Assert.Equal(["Same.Coins", "Typed.IsItself"], Tests(tree, "cart.hpp", "cpp:Coin.operator==(const Coin&)const"));
    }

    /// <summary>A change of a type a base's template is given chooses the test of what is built on it, as one of a type a value holds does.</summary>
    [Fact]
    public void AChangeOfATypeABaseIsGiven_ChoosesItsTest()
    {
        var tree = AffectedTree.Of(
            ("order.hpp", "#pragma once\nstruct Order {\n  int size = 1;\n};\n"),
            ("repo.hpp", "#pragma once\ntemplate <class T> struct Repo { T last; };\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../order.hpp"
                #include "../repo.hpp"
                struct Orders : Repo<Order> { int count() { return 0; } };
                TEST(Of, Orders) { Orders orders; EXPECT_EQ(0, orders.count()); }
                TEST(No, Orders) { EXPECT_EQ(0, 0); }
                """));

        Assert.Equal(["Of.Orders"], Tests(tree, "order.hpp", "cpp:Order"));
    }

    /// <summary>
    /// What a value runs that braces make and no word says is reached however deep they stand: the initializer of a field left out, and what a copy the compiler
    /// makes copies.
    /// </summary>
    [Theory]
    [InlineData("cpp:free_port()")]
    [InlineData("cpp:Text.Text(const Text&)")]
    public void AChangeOfWhatBracesRun_ChoosesTheTest(string changed)
    {
        var tree = AffectedTree.Of(
            ("config.hpp", """
                #pragma once
                inline int free_port() { return 1; }
                struct Text { Text() { } Text(const Text&) { } };
                struct Name { Text text; };
                struct Config { Name name; int port = free_port(); };
                struct Outer { Config inner; int size; };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../config.hpp"
                TEST(Deep, Holds) { Name given; Outer all[] = {{{given}, 1}, {{}, 2}}; EXPECT_EQ(1, all[0].size); }
                TEST(No, Holds) { EXPECT_EQ(0, 0); }
                """));

        Assert.Equal(["Deep.Holds"], Tests(tree, "config.hpp", changed));
    }

    /// <summary>
    /// What a template writes of its parameters is bound where it is used and not where it is written, so a change of a function chooses the test that comes to it
    /// through the template and no test that gives the template another type; and nothing is said of the places that write its name.
    /// </summary>
    [Fact]
    public void AChangeOfWhatATemplateCallsByItsParameter_ChoosesTheTestThatGivesItThatType_AndDoubtsNothing()
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", "#pragma once\nstruct Cart {\n  int size() { return 2; }\n};\nstruct Coin {\n  int size() { return 1; }\n};\n"),
            ("vendor/frame.hpp", "#pragma once\ntemplate <class T> int shown(T& of) { return of.size(); }\ntemplate <class T> int unused(T& of) { return of.size(); }\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                #include "../vendor/frame.hpp"
                TEST(Shop, Carts) { Cart cart; EXPECT_EQ(2, shown(cart)); }
                TEST(Shop, Coins) { Coin coin; EXPECT_EQ(1, shown(coin)); }
                """));

        Assert.Equal(["Shop.Carts"], Tests(tree, "cart.hpp", "cpp:Cart.size()"));
        Assert.Empty(tree.Affected("cart.hpp", "cpp:Cart.size()").Doubts);
    }

    /// <summary>
    /// A person who changes a function that a loop over a range may call, which clang does not say, is told how many places may, in one line of their file; and one
    /// who changes another function is told nothing of them.
    /// </summary>
    [Fact]
    public void AChangedNameThatNothingBinds_IsSaidWithHowManyPlacesMayMeanIt_AndNoOtherIs()
    {
        var tree = AffectedTree.Of(
            ("pile.hpp", "#pragma once\nstruct Pile { int all[2]; };\ninline int* begin(Pile& of) { return of.all; }\ninline int* end(Pile& of) { return of.all + 2; }\ninline int alone() { return 3; }\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../pile.hpp"
                TEST(Shop, Counts) { Pile pile{}; int sum = 0; 
                  for (int one : pile) sum += one;
                  for (int one : pile) sum += one;
                  EXPECT_EQ(0, sum); }
                """));

        IReadOnlyList<string> Said(string id) => [.. tree.Affected("pile.hpp", id).Doubts.Select(doubt => $"{doubt.Kind} {doubt.Path}: {doubt.Why}")];

        Assert.Empty(Said("cpp:alone()"));
        Assert.Equal(["unboundName pile.hpp: 'begin' changed in it, and 2 place(s) in 1 file(s) that nothing binds may mean it by that name, so a test that reaches the change through those alone is not chosen"], Said("cpp:begin(Pile&)"));
    }

    /// <summary>
    /// Two programs of a tree may each define a function of one name, and give one template their own: a change of the one is met by the tests that come to it
    /// through the template, as by those that call it.
    /// </summary>
    [Fact]
    public void AFunctionTwoProgramsDefine_IsMetThroughAnInstance()
    {
        static (string, string) Config(string app, int size) => ($"{app}/config.hpp", $"#pragma once\nstruct Config {{\n  int size() const {{ return {size}; }}\n}};\n");
        static (string, string) Test(string app, string call) => ($"{app}/test.cpp", $"#include <gtest/gtest.h>\n#include \"config.hpp\"\n#include \"../shown.hpp\"\nTEST({app}, Shows) {{ Config config; EXPECT_EQ(2, {call}); }}\n");
        (string, string) shown = ("shown.hpp", "#pragma once\ntemplate <class T> int shown(const T& of) { return of.size(); }\n");

        var through = AffectedTree.Of(shown, Config("app1", 2), Config("app2", 3), Test("app1", "shown(config)"), Test("app2", "shown(config)"));
        var direct = AffectedTree.Of(shown, Config("app1", 2), Config("app2", 3), Test("app1", "config.size()"), Test("app2", "config.size()"));

        Assert.Contains("app1.Shows", Tests(through, "app1/config.hpp", "cpp:Config.size()const"));
        Assert.Equal(Tests(direct, "app1/config.hpp", "cpp:Config.size()const"), Tests(through, "app1/config.hpp", "cpp:Config.size()const"));
    }

    /// <summary>
    /// What a template runs of the type one source gives it chooses that source's tests, and no other source's, though both take in the template and a header's place
    /// that uses it; what a header's own place runs through it chooses the tests of each that comes to the place.
    /// </summary>
    [Fact]
    public void WhatOneSourcesInstanceRuns_ChoosesNoOtherSourcesTests()
    {
        static (string, string) Test(string name) => ($"{name}.cpp", $"#include <gtest/gtest.h>\n#include \"place.hpp\"\n#include \"{name}.hpp\"\nTEST({name}, Gives) {{ {name} own; EXPECT_EQ(2, shown(own)); }}\nTEST({name}, Places) {{ EXPECT_EQ(1, place()); }}\n");
        static (string, string) Type(string name) => ($"{name}.hpp", $"#pragma once\nstruct {name} {{\n  int size() const {{ return 2; }}\n}};\n");
        var tree = AffectedTree.Of(
            ("place.hpp", "#pragma once\nstruct Base {\n  int size() const { return 1; }\n};\ntemplate <class T> int shown(const T& of) { return of.size(); }\ninline int place() { Base base; return shown(base); }\n"),
            Type("Cart"), Type("Pile"), Test("Cart"), Test("Pile"));

        Assert.Equal(["Cart.Gives"], Tests(tree, "Cart.hpp", "cpp:Cart.size()const"));
        Assert.Equal(["Pile.Gives"], Tests(tree, "Pile.hpp", "cpp:Pile.size()const"));
        Assert.Equal(["Cart.Places", "Pile.Places"], Tests(tree, "place.hpp", "cpp:Base.size()const").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Two programs of a tree, each with a header that defines a function of one name: what the one's place runs through a template chooses what it would if the place called it, its own test
    /// among them, wherever in the other's a line of the sources that take them in falls.
    /// </summary>
    [Theory]
    [InlineData("  return other(1);")]
    [InlineData("  return 1;")]
    public void APlaceTwoProgramsDefine_LeadsThroughItsOwnHeadersInstance(string onTheLine)
    {
        AffectedTree Calling(string one, string two) => AffectedTree.Of(
            ("runs.hpp", "#pragma once\ninline int one(int x) { return x; }\ninline int two(long x) { return x > 0 ? 1 : 0; }\ninline int other(int x) { return x; }\ntemplate <class T> int shown(T x) { return one(x); }\ntemplate <class T> int listed(T x) { return two(x); }\n"),
            ("a/place.hpp", $"#pragma once\n#include \"../runs.hpp\"\ninline int place() {{ return {one}(1); }}\n"),
            ("b/place.hpp", $"#pragma once\n#include \"../runs.hpp\"\ninline int place() {{\n  if ({two}(1) > 9) {{ return 0; }}\n{onTheLine}\n}}\n"),
            ("a/test.cpp", "#include <gtest/gtest.h>\n#include \"place.hpp\"\n\n\nTEST(A, Own) { EXPECT_EQ(1, shown('a')); }\nTEST(A, Places) { EXPECT_EQ(1, place()); }\n"),
            ("b/test.cpp", "#include <gtest/gtest.h>\n#include \"place.hpp\"\n\n\nTEST(B, Own) { EXPECT_EQ(1, listed('a')); }\nTEST(B, Places) { EXPECT_EQ(1, place()); }\n"));

        var (through, direct) = (Calling("shown", "listed"), Calling("one", "two"));

        foreach (var (changed, own) in new[] { ("cpp:one(int)", "A"), ("cpp:two(long)", "B") })
        {
            var tests = Tests(through, "runs.hpp", changed).Order(StringComparer.Ordinal).ToList();

            Assert.Contains($"{own}.Own", tests);
            Assert.Contains($"{own}.Places", tests);
            Assert.Equal(Tests(direct, "runs.hpp", changed).Order(StringComparer.Ordinal), tests);
        }
    }

    /// <summary>Instances of a template that run the same are said as one, whatever types they are given: a change of what they run is met by the test that gives either.</summary>
    [Fact]
    public void InstancesThatRunTheSame_AreOne_AndEachPlaceLeadsThere()
    {
        var tree = AffectedTree.Of(
            ("shown.hpp", "#pragma once\ninline int one(long x) { return x > 0 ? 1 : 0; }\ntemplate <class T> int shown(T of) { return one(of); }\ntemplate <class T> int back(T of, int left) { return left == 0 ? shown(of) : back(of, left - 1); }\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../shown.hpp"
                TEST(Shop, Whole) { EXPECT_EQ(1, shown(1)); }
                TEST(Shop, Long) { EXPECT_EQ(1, shown(1L)); }
                TEST(Shop, Back) { EXPECT_EQ(1, back(short(1), 2)); }
                TEST(Shop, IsNone) { EXPECT_EQ(1, 1); }
                """));

        Assert.Equal(["Shop.Back", "Shop.Long", "Shop.Whole"], Tests(tree, "shown.hpp", "cpp:one(long)").Order(StringComparer.Ordinal));
        Assert.Equal("back -> cpp:back(T,int); back -> cpp:shown(T); back -> shown; shown -> cpp:one(long)", string.Join("; ", new[] { "shown.hpp", "tests/test.cpp" }.SelectMany(path => tree.Queries.ExtractOf(path)!.Edges ?? []).Where(edge => CodeGraphGeneratedMember.Is(edge.From)).Select(edge => $"{CodeGraphGeneratedMember.SymbolOf(edge.From).Split(" #")[0]} -> {(CodeGraphGeneratedMember.Is(edge.To) ? CodeGraphGeneratedMember.SymbolOf(edge.To).Split(" #")[0] : edge.To)}").Order(StringComparer.Ordinal)));
    }

    /// <summary>What a template takes of the type it is given that is no function - a constant, an enumerator, an alias, a class's own constant or initializer - leads to it from the place that gives the type.</summary>
    [Theory]
    [InlineData("cpp:Cart.limit", "Limit")]
    [InlineData("cpp:Cart.most", "Most")]
    [InlineData("cpp:Cart.Item", "Item")]
    [InlineData("cpp:Cart.kept", "Kept")]
    [InlineData("cpp:Cart.left", "Left")]
    [InlineData("cpp:Cart.big", "Big")]
    [InlineData("cpp:Cart.begin()", "Sum")]
    [InlineData("cpp:Cart.braced", "Braced")]
    [InlineData("cpp:Cart.Named", "Named")]
    [InlineData("cpp:Cart.counted", "Counted")]
    [InlineData("cpp:Cart.Base", "Based")]
    public void WhatATemplateTakesOfItsType_LeadsToTheTestThatGivesIt(string changed, string test)
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                struct Cart {
                  static constexpr int limit = 3;
                  enum { most = 4 };
                  using Item = char;
                  static constexpr int kept = 5;
                  static constexpr int left = 6;
                  static constexpr int big = 7;
                  static constexpr int braced = 8;
                  static constexpr int counted = 9;
                  using Named = short;
                  struct Base { int size; };
                  int all[2];
                  int* begin() { return all; }
                  int* end() { return all + 2; }
                };
                """),
            ("takes.hpp", """
                #pragma once
                template <class T> int limit() { return T::limit; }
                template <class T> int most() { return T::most; }
                template <class T> int item() { return sizeof(typename T::Item); }
                template <class T> struct Traits { static constexpr int kept = T::kept + 1; };
                template <class T> struct Left { int left = T::left; };
                template <class T> constexpr int big = T::big * 2;
                template <class T> int sum(T& of) { int all = 0; for (int one : of) all += one; return all; }
                template <class T> struct Braced { int braced = T::braced; };
                template <class T> struct Named { using Type = typename T::Named; };
                template <class T> struct Counted { enum { count = T::counted + 1 }; };
                template <class T> struct Based : T::Base { };
                """),
            ("checks.hpp", "#pragma once\n#include \"cart.hpp\"\nstatic_assert(Cart::big == 7 && Cart::left == 6);\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                #include "../takes.hpp"
                #include "../checks.hpp"
                TEST(Takes, Limit) { EXPECT_EQ(3, limit<Cart>()); }
                TEST(Takes, Most) { EXPECT_EQ(4, most<Cart>()); }
                TEST(Takes, Item) { EXPECT_EQ(1, item<Cart>()); }
                TEST(Takes, Kept) { EXPECT_EQ(6, Traits<Cart>::kept); }
                TEST(Takes, Left) { Left<Cart> one; EXPECT_EQ(6, one.left); }
                TEST(Takes, Big) { EXPECT_EQ(14, big<Cart>); }
                TEST(Takes, Sum) { Cart cart{}; EXPECT_EQ(0, sum(cart)); }
                TEST(Takes, Braced) { Braced<Cart> one{}; EXPECT_EQ(8, one.braced); }
                TEST(Takes, Named) { EXPECT_EQ(2, sizeof(Named<Cart>::Type)); }
                TEST(Takes, Counted) { EXPECT_EQ(10, Counted<Cart>::count); }
                TEST(Takes, Based) { EXPECT_EQ(4, sizeof(Based<Cart>)); }
                """));

        Assert.Equal([$"Takes.{test}"], Tests(tree, "cart.hpp", changed));
    }

    /// <summary>
    /// A copy the compiler writes copies each value the class holds, however it holds it - in a library's class, in an instance of a template, by a template that asks the compiler for it -
    /// so a change of how one is copied chooses the test that copies the whole.
    /// </summary>
    [Fact]
    public void HowAValueIsCopied_ChoosesTheTestsThatCopyWhatHoldsIt()
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                #include <gtest/gtest.h>
                struct Cart { int size; Cart& operator=(const Cart& other) { size = other.size; return *this; } };
                struct Coin { int size; Coin& operator=(const Coin& other) { size = other.size; return *this; } };
                struct Order { testing::Pair<Cart> all; };
                template <class T> struct Box { T held; };
                template <class T> struct Asked { T held; Asked& operator=(const Asked&) = default; };
                template <class T> void given(T& to, const T& from) { to = from; }
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                TEST(Copies, Library) { testing::Pair<Cart> one{}, two{}; one = two; }
                TEST(Copies, Holder) { Order one{}, two{}; one = two; }
                TEST(Copies, Instance) { Box<Cart> one{}, two{}; one = two; }
                TEST(Copies, Asked) { Asked<Cart> one{}, two{}; one = two; }
                TEST(Copies, Template) { Order one{}, two{}; given(one, two); }
                TEST(Copies, Coins) { Box<Coin> one{}, two{}; one = two; }
                TEST(Copies, Nothing) { Order one{}; (void)one; }
                """));

        Assert.Equal(["Copies.Asked", "Copies.Holder", "Copies.Instance", "Copies.Library", "Copies.Template"], Tests(tree, "cart.hpp", "cpp:Cart.operator=(const Cart&)").Order(StringComparer.Ordinal));
        Assert.Equal(["Copies.Coins"], Tests(tree, "cart.hpp", "cpp:Coin.operator=(const Coin&)"));
    }

    /// <summary>The memory a class gives its own values is taken by a word that names no function: a change of it chooses the tests that use the class.</summary>
    [Fact]
    public void HowAValuesMemoryIsTaken_ChoosesTheTestsOfItsClass()
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                using Size = decltype(sizeof(0));
                struct Cart {
                  int size;
                  void* operator new(Size size) { return ::operator new(size); }
                  void operator delete(void* at) { ::operator delete(at); }
                };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                TEST(Memory, Taken) { Cart* cart = new Cart{1}; EXPECT_EQ(1, cart->size); delete cart; }
                TEST(Memory, Untouched) { EXPECT_EQ(1, 1); }
                """));

        Assert.Equal(["Memory.Taken"], Tests(tree, "cart.hpp", "cpp:Cart.operator new(Size)"));
        Assert.Equal(["Memory.Taken"], Tests(tree, "cart.hpp", "cpp:Cart.operator delete(void*)"));
    }

    /// <summary>An iterator may be compared by a function that is no member of it, which clang names nowhere: a change of that one is said by its own name.</summary>
    [Fact]
    public void AnIteratorsFreeOperator_IsSaidByItsName()
    {
        var tree = AffectedTree.Of(
            ("pile.hpp", """
                #pragma once
                struct Step { int at; int operator*() const { return at; } Step& operator++() { ++at; return *this; } };
                inline bool operator!=(const Step& a, const Step& b) { return a.at != b.at; }
                struct Pile { Step begin() const { return {0}; } Step end() const { return {2}; } };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../pile.hpp"
                TEST(Shop, Counts) { Pile pile; int sum = 0; for (int one : pile) sum += one; EXPECT_EQ(1, sum); }
                """));

        Assert.Equal(["Shop.Counts"], Tests(tree, "pile.hpp", "cpp:Step.operator++()"));
        Assert.Contains("'operator!=' changed in it, and 1 place(s) in 1 file(s)", Assert.Single(tree.Affected("pile.hpp", "cpp:operator!=(const Step&,const Step&)").Doubts).Why, StringComparison.Ordinal);
    }

    /// <summary>A template whose body another source holds, with the instances that source asks for, leads there by its own name.</summary>
    [Fact]
    public void AnInstanceAnotherSourceAsksFor_IsMetByTheTestThatCallsIt()
    {
        var tree = AffectedTree.Of(
            ("config.hpp", "#pragma once\nstruct Config {\n  int size() const { return 2; }\n};\ntemplate <class T> int shown(const T& of);\n"),
            ("shown.cpp", "#include \"config.hpp\"\ntemplate <class T> int shown(const T& of) { return of.size(); }\ntemplate int shown<Config>(const Config&);\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../config.hpp"
                TEST(Shop, Shows) { Config config; EXPECT_EQ(2, shown(config)); }
                TEST(Shop, IsNone) { EXPECT_EQ(1, 1); }
                """));

        Assert.Equal(["Shop.Shows"], Tests(tree, "config.hpp", "cpp:Config.size()const"));
    }

    /// <summary>One that source uses itself, in another it writes out and in code of its own, is no less met by a test that calls it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInstanceItsOwnSourceUsesToo_IsMetByTheTestThatCallsIt(bool isTakenIn)
    {
        const string Bodies = "#include \"config.hpp\"\ntemplate <class T> int shown(const T& of) { return of.size(); }\ntemplate <class T> int twice(const T& of) { return shown(of) * 2; }\n";
        var tree = AffectedTree.Of(
            ("config.hpp", "#pragma once\nstruct Config {\n  int size() const { return 2; }\n};\ntemplate <class T> int shown(const T& of);\ntemplate <class T> int twice(const T& of);\n"),
            ("bodies.inl", isTakenIn ? Bodies : "\n"),
            ("shown.cpp", (isTakenIn ? "#include \"bodies.inl\"\n" : Bodies) + """
                int local(const Config& of) { return shown(of); }
                template int twice<Config>(const Config&);
                template int shown<Config>(const Config&);
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../config.hpp"
                TEST(Shop, Shows) { Config config; EXPECT_EQ(2, shown(config)); }
                TEST(Shop, Twice) { Config config; EXPECT_EQ(4, twice(config)); }
                TEST(Shop, IsNone) { EXPECT_EQ(1, 1); }
                """));

        Assert.Equal(["Shop.Shows", "Shop.Twice"], Tests(tree, "config.hpp", "cpp:Config.size()const").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a template takes of its type where clang makes no instance of it - in another name's template, a parameter's default - is said by its name to
    /// whoever changes that, and what an instance's body means there is none of it.
    /// </summary>
    [Theory]
    [InlineData("cpp:Cart.Item", "Item")]
    [InlineData("cpp:Cart.room", "room")]
    [InlineData("cpp:Cart.first", "first")]
    [InlineData("cpp:Cart.Kept", "Kept")]
    [InlineData("cpp:Cart.count", "count")]
    [InlineData("cpp:Cart.wide", "wide")]
    [InlineData("cpp:Cart.held", "held")]
    [InlineData("cpp:N()", null)]
    [InlineData("cpp:Cart.size", null)]
    public void WhatATemplateTakesWhereNoInstanceIs_IsSaidByItsName(string changed, string? name)
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", "#pragma once\nstruct Cart {\n  using Item = char;\n  static constexpr int room = 6;\n  static constexpr int size = 7;\n  static constexpr int first = 8;\n  using Kept = int;\n  static constexpr int count = 9;\n  static constexpr int wide = 10;\n  static constexpr int held = 11;\n};\ninline int N() { return 12; }\nstruct Config { int held() const { return 13; } };\n"),
            ("takes.hpp", """
                #pragma once
                #include <gtest/gtest.h>
                template <class T> using item_t = typename T::Item;
                template <class T, int N = T::room> int room() { return N; }
                template <class T> int size() { return T::size; }
                template <class T, int N = T::first> int first();
                template <class T, int N> int first() { return N; }
                template <class T, class = void> struct Keeps { static constexpr bool value = false; };
                template <class T> struct Keeps<T, testing::Void<typename T::Kept>> { static constexpr bool value = sizeof(T) > 99; };
                template <class T, int N = T::count> int count() { return testing::Sized{N}.count; }
                template <class T, int N = T::wide> constexpr int wide = N;
                template <class T, int N = T::held> int held(const Config& of) { return of.held() + N; }
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                #include "../takes.hpp"
                TEST(Takes, Item) { EXPECT_EQ(1, sizeof(item_t<Cart>)); }
                TEST(Takes, Room) { EXPECT_EQ(6, room<Cart>()); }
                TEST(Takes, Size) { EXPECT_EQ(7, size<Cart>()); }
                TEST(Takes, First) { EXPECT_EQ(8, first<Cart>()); }
                TEST(Takes, Count) { EXPECT_EQ(9, count<Cart>()); }
                TEST(Takes, Unmet) { EXPECT_EQ(10, wide<Cart>); }
                TEST(Takes, Held) { EXPECT_EQ(24, held<Cart>(Config{})); }
                TEST(Takes, Kept) { EXPECT_FALSE(Keeps<int>::value); }
                """));

        Assert.Equal(name is null ? [] : [$"'{name}' changed in it, and 1 place(s) in 1 file(s)"], tree.Affected("cart.hpp", changed).Doubts.Select(doubt => doubt.Why.Split(" that nothing binds")[0]));
    }

    /// <summary>A loop runs what its range's and its iterator's own instances do, and through a library's range or iterator what the tree's inside it does.</summary>
    [Theory]
    [InlineData("cpp:skip(const Cart&)", "Loops.Shelf")]
    [InlineData("cpp:Step.operator--()", "Loops.Back")]
    [InlineData("cpp:Step.operator++()", "Loops.Between", "Loops.View")]
    [InlineData("cpp:Pile.begin()const", "Loops.View")]
    public void WhatALoopsInstancesRun_IsMetByTheTestThatLoops(string changed, params string[] tests)
    {
        var tree = AffectedTree.Of(
            ("cart.hpp", """
                #pragma once
                #include <gtest/gtest.h>
                struct Cart { int size; };
                inline bool skip(const Cart& cart) { return cart.size > 9; }
                template <class T> struct Walk { T* at; T& operator*() const { return *at; } Walk& operator++() { do ++at; while (skip(*at)); return *this; } bool operator!=(const Walk& other) const { return at != other.at; } };
                template <class T> struct Shelf { T all[3]; Walk<T> begin() { return {all}; } Walk<T> end() { return {all + 2}; } };
                struct Step { int at; int operator*() const { return at; } Step& operator++() { ++at; return *this; } Step& operator--() { --at; return *this; } bool operator!=(const Step& other) const { return at != other.at; } };
                struct Pile { Step begin() const { return {0}; } Step end() const { return {2}; } };
                struct Turned { testing::Back<Step> begin() const { return {{2}}; } testing::Back<Step> end() const { return {{0}}; } };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../cart.hpp"
                TEST(Loops, Shelf) { Shelf<Cart> shelf{}; int sum = 0; for (Cart& one : shelf) sum += one.size; EXPECT_EQ(0, sum); }
                TEST(Loops, Back) { Turned turned; int sum = 0; for (int one : turned) sum += one; EXPECT_EQ(1, sum); }
                TEST(Loops, View) { Pile pile; testing::View<Pile> view{&pile}; int sum = 0; for (int one : view) sum += one; EXPECT_EQ(1, sum); }
                TEST(Loops, Between) { testing::Between<Step> between{{0}, {2}}; int sum = 0; for (int one : between) sum += one; EXPECT_EQ(1, sum); }
                """));

        Assert.Equal(tests, Tests(tree, "cart.hpp", changed).Order(StringComparer.Ordinal));
    }

    /// <summary>A function of the repository's that overrides a library's is called by the library, which no code of the repository says: a change of it, or of what it calls, chooses the test that makes a value of its class.</summary>
    [Theory]
    [InlineData("cpp:helper()")]
    [InlineData("cpp:Count.Create()")]
    public void WhatOverridesALibrarysFunction_IsMetByWhoeverMakesItsClass(string changed)
    {
        var tree = AffectedTree.Of(
            ("count.hpp", """
                #pragma once
                #include <gtest/gtest.h>
                inline testing::Test* helper() { return nullptr; }
                struct Count : testing::FactoryBase {
                  testing::Test* Create() override { return helper(); }
                };
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../count.hpp"
                TEST(Library, Calls) { Count count; EXPECT_TRUE(testing::Take(&count)); }
                TEST(Library, IsNone) { EXPECT_TRUE(true); }
                """));

        Assert.Equal(["Library.Calls"], Tests(tree, "count.hpp", changed));
    }

    /// <summary>What Boost runs around a test of a suite's fixture is the fixture's, or the nearest base's that has it, in whatever file, and never a hidden one.</summary>
    [Fact]
    public void AFixturesBase_IsRunAroundTheTestsOfItsSuite()
    {
        var tree = AffectedTree.Of(
            ("code.h", Code),
            ("tests/database.h", "#pragma once\n#include \"../code.h\"\nstruct Store { void setup() { lowest(); } void teardown() { other::lowest(); } };\nstruct Database : Store { void setup() { fill(); } };\n"),
            ("tests/test.cpp", """
                #include <boost/test/unit_test.hpp>
                #include "database.h"
                struct Shop : Database { int size; };
                BOOST_FIXTURE_TEST_SUITE(shop, Shop)
                BOOST_AUTO_TEST_CASE(Sells) { size = 1; }
                BOOST_AUTO_TEST_SUITE_END()
                BOOST_AUTO_TEST_CASE(Alone) {}
                """));

        Assert.Equal(["Sells"], Tests(tree, "code.h", "cpp:fill()"));
        Assert.Equal(["Sells"], Tests(tree, "code.h", "cpp:other.lowest()"));
        Assert.Empty(Tests(tree, "code.h", "cpp:lowest()"));
    }

    /// <summary>A test Boost is given in code runs its function, and a fixture of the whole module is run by every test of it.</summary>
    [Fact]
    public void ATestRegisteredInCode_RunsItsFunction()
    {
        var tree = AffectedTree.Of(
            ("code.h", Code),
            ("tests/test.cpp", """
                #include <boost/test/unit_test.hpp>
                #include "../code.h"
                void adds() { add(1); }
                void none() {}
                void suites() {
                    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE(&adds));
                    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE(&none));
                }
                """));

        Assert.Equal(["adds"], Tests(tree, "code.h", "cpp:add(int)"));
    }
}
