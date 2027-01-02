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
    /// A constructor is run where clang says a value is made by it, in whatever form code asks for the value: a change of it chooses each test that comes to such a place, and none that only
    /// names its class - a pointer to one, a reference, what runs another of its constructors.
    /// </summary>
    [Fact]
    public void AChangedConstructor_ChoosesTheTestsThatRunIt_AndNoneThatOnlyNameItsClass()
    {
        // Each way of making one, and whether it runs the constructor of no arguments.
        (string Name, bool Runs, string Code)[] ways =
        [
            ("Declared", true, "TEST(Declared, Is) { Cart cart; (void)cart; }"),
            ("Braced", true, "TEST(Braced, Is) { Cart cart{}; (void)cart; }"),
            ("Temporary", true, "TEST(Temporary, Is) { Cart(); }"),
            ("New", true, "TEST(New, Is) { delete new Cart; }"),
            ("Array", true, "TEST(Array, Is) { Cart carts[2]; (void)carts; }"),
            ("Library", true, "TEST(Library, Is) { testing::Pair<Cart> both; (void)both; }"),
            ("Template", true, "template <class T> T made() { return T(); }\nTEST(Template, Is) { made<Cart>(); }"),
            ("Deep", true, "template <class T> struct Held { T one; };\ntemplate <class T> void hold() { Held<T> held; (void)held; }\nTEST(Deep, Is) { hold<Cart>(); }"),
            ("Alias", true, "using Trolley = Cart;\nTEST(Alias, Is) { Trolley cart; (void)cart; }"),
            ("Auto", true, "TEST(Auto, Is) { auto cart = Cart{}; (void)cart; }"),
            ("Returned", true, "static Cart give() { return {}; }\nTEST(Returned, Is) { give(); }"),
            ("Default", true, "static int take(const Cart& cart = Cart()) { return 1; }\nTEST(Default, Is) { take(); }"),
            ("Given", true, "static int taken(Cart) { return 1; }\nTEST(Given, Is) { taken({}); }"),
            ("Field", true, "struct Order { Cart cart; };\nTEST(Field, Is) { Order order; (void)order; }"),
            ("Written", true, "struct Kept { Cart cart; Kept() {} };\nTEST(Written, Is) { Kept kept; (void)kept; }"),
            ("Filled", true, "struct Full { Cart* cart = new Cart; };\nTEST(Filled, Is) { Full full; (void)full; }"),
            ("Built", true, "struct Large : Cart { int more; };\nTEST(Built, Is) { Large large; (void)large; }"),
            ("Inherits", true, "struct Wide : Cart { using Cart::Cart; };\nTEST(Inherits, Is) { Wide wide; (void)wide; }"),
            ("Chained", true, "TEST(Chained, Is) { Cart cart(1, 2); (void)cart; }"),
            ("Static", true, "static Cart& one() { static Cart cart; return cart; }\nTEST(Static, Is) { one(); }"),
            ("Lambda", true, "TEST(Lambda, Is) { auto make = [] { return Cart(); }; make(); }"),
            ("Fixture", true, "struct Fixture : testing::Test, Cart {};\nTEST_F(Fixture, Is) { EXPECT_EQ(1, 1); }"),
            ("Copied", false, "TEST(Copied, Is) { static Cart* one; Cart other = *one; Cart all[] = {{*one}}; (void)other; (void)all; }"),
            ("Fielded", true, "struct Fielded : testing::Test { Cart cart; };\nTEST_F(Fielded, Is) { EXPECT_EQ(1, 1); }"),
            ("Based", true, "struct Lower : testing::Test { Cart cart; };\nstruct Based : Lower {};\nTEST_F(Based, Is) { EXPECT_EQ(1, 1); }"),
            ("Pointer", false, "TEST(Pointer, Is) { Cart* cart = nullptr; (void)cart; }"),
            ("Reference", false, "static int size(const Cart& cart) { return cart.size; }\nTEST(Reference, Is) { int (*sized)(const Cart&) = &size; (void)sized; }"),
            ("Sized", false, "TEST(Sized, Is) { EXPECT_EQ(4, (int)sizeof(Cart)); }"),
            ("Other", false, "TEST(Other, Is) { Cart cart(1); (void)cart; }"),
            ("Typed", false, "struct Row { Cart* cart; };\nTEST(Typed, Is) { Row row{}; (void)row; }"),
        ];
        var tree = AffectedTree.Of(
            ("cart.hpp", "#pragma once\nstruct Cart {\n  int size;\n  Cart();\n  explicit Cart(int size);\n  Cart(int one, int other);\n};\n"),
            ("cart.cpp", "#include \"cart.hpp\"\nCart::Cart() { size = 0; }\nCart::Cart(int size) : size(size) {}\nCart::Cart(int one, int other) : Cart() { size = one + other; }\n"),
            ("tests/test.cpp", $"#include <gtest/gtest.h>\n#include \"../cart.hpp\"\n{string.Join('\n', ways.Select(way => way.Code))}\n"));

        // Said as one text, so that one that fails says every way at once.
        Assert.Equal(string.Join(' ', ways.Where(way => way.Runs).Select(way => $"{way.Name}.Is").Order(StringComparer.Ordinal)), string.Join(' ', Tests(tree, "cart.cpp", "cpp:Cart.Cart()")));

        // A type that takes the constructors of its base over names each of them.
        Assert.Equal(["Inherits.Is", "Other.Is"], Tests(tree, "cart.cpp", "cpp:Cart.Cart(int)"));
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

    /// <summary>A template's body in a file of its own chooses the tests that run it, whatever of C++'s endings the file has.</summary>
    [Theory]
    [InlineData("tpp")]
    [InlineData("tcc")]
    [InlineData("txx")]
    [InlineData("h++")]
    public void ATemplatesBodyInAFileOfItsOwn_ChoosesTheTestsThatRunIt(string ending)
    {
        var body = $"bodies.{ending}";
        var tree = AffectedTree.Of(
            (body, "template <class T> T twice(T of) { return of + of; }\ntemplate <class T> T same(T of) { return of; }\n"),
            ("math.hpp", $"#pragma once\ntemplate <class T> T twice(T of);\ntemplate <class T> T same(T of);\n#include \"{body}\"\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../math.hpp"
                TEST(Shop, Twice) { EXPECT_EQ(4, twice(2)); }
                TEST(Shop, Same) { EXPECT_EQ(2, same(2)); }
                """));

        var affected = tree.Affected(body, tree.Queries.ExtractOf(body)!.Nodes.Single(node => node.Name == "twice").Id.Whole());

        Assert.Equal(["Shop.Twice"], affected.Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name));
        Assert.Empty(affected.Doubts);
    }

    /// <summary>
    /// A list of macro uses is the text of each declaration that includes it within itself - an enumeration, a function's body, a table -: a line changed or
    /// added chooses the tests of those, and of what a line of it names, whatever the file's ending, and no other; where one of them is an enumeration, of each constant, whose
    /// value a line more moves.
    /// </summary>
    [Theory]
    [InlineData("def", "COLOR(red, 1)\nCOLOR(green, 7)\nCOLOR(blue, 3)\n")]
    [InlineData("inl", "COLOR(red, 1)\nCOLOR(green, 7)\nCOLOR(blue, 3)\n")]
    [InlineData("def", "COLOR(red, 1)\nCOLOR(amber, 9)\nCOLOR(green, 2)\nCOLOR(blue, 3)\n")]
    [InlineData("hpp", "COLOR(red, 1)\nCOLOR(amber, 9)\nCOLOR(green, 2)\nCOLOR(blue, 3)\n")]
    [InlineData("def", "COLOR(red, 1)\nCOLOR(green, 2)\n")]
    public void AListOfMacroUses_IsTheTextOfWhatIncludesItWithinItself(string ending, string changed)
    {
        var list = $"colors.{ending}";
        (string Path, string Text)[] files =
        [
            (list, "COLOR(red, 1)\nCOLOR(green, 2)\nCOLOR(blue, 3)\n"),
            ("color.hpp", $"#pragma once\nenum Color {{\n#define COLOR(name, value) name,\n#include \"{list}\"\n#undef COLOR\n  last\n}};\nconst char* shown(int of);\nint tabled(int at);\nint other();\n"),
            ("color.cpp", $$"""
                #include "color.hpp"
                const char* shown(int of) {
                  switch (of) {
                #define COLOR(name, value) case value: return #name;
                #include "{{list}}"
                #undef COLOR
                  }
                  return "";
                }
                #define COLOR(name, value) value,
                static const int rows[] = {
                #include "{{list}}"
                };
                #undef COLOR
                int tabled(int at) { return rows[at]; }
                int other() { return 4; }
                """),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../color.hpp"
                TEST(Shop, Shows) { EXPECT_EQ(0, shown(1)[0] - 'r'); }
                TEST(Shop, Green) { EXPECT_EQ(1, green); }
                TEST(Shop, Tabled) { EXPECT_EQ(1, tabled(0)); }
                TEST(Shop, IsNone) { EXPECT_EQ(4, other()); }
                """),
        ];
        var before = AffectedTree.Of(files);
        files[0] = (list, changed);
        var tree = before.With(files);
        var affected = tree.AffectedSince(before, [.. tree.ChangesSince(before)]);

        Assert.Equal(["Shop.Green", "Shop.Shows", "Shop.Tabled"], affected.Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(affected.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.UnreadLanguage);
    }

    /// <summary>
    /// A list included at a file's top is what each file that includes it makes of it, so a line of it may be met by all it is loaded with, though something names what one of them
    /// makes; a use of a macro the file itself takes in is one thing to all, met by what names it, and by all where nothing does.
    /// </summary>
    [Fact]
    public void AMacroUseAtAFilesTop_IsWhatItsFileIsLoadedWith_ButOfItsOwnMacro()
    {
        var tree = AffectedTree.Of(
            ("commands.def", "COMMAND(add)\nCOMMAND(sub)\n"),
            ("commands.hpp", "#pragma once\n#define COMMAND(name) inline int name() { return 1; }\n#include \"commands.def\"\n#undef COMMAND\nint count();\n"),
            ("commands.cpp", """
                #include "commands.hpp"
                static int held = 0;
                static int put(int (*of)()) { return held += of(); }
                #define COMMAND(name) static int put_##name = put(name);
                #include "commands.def"
                int count() { return held; }
                """),
            ("flag.hpp", "#pragma once\n#define FLAG(name) inline int name() { return 1; }\n#define HELD(name) static int held_##name = 1;\n"),
            ("flags.hpp", "#pragma once\n#include \"flag.hpp\"\nFLAG(red)\nFLAG(blue)\nHELD(one)\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../commands.hpp"
                TEST(Shop, Adds) { EXPECT_EQ(1, add()); }
                TEST(Shop, Counts) { EXPECT_EQ(2, count()); }
                """),
            ("tests/flags.cpp", """
                #include <gtest/gtest.h>
                #include "../flags.hpp"
                TEST(Shop, Red) { EXPECT_EQ(1, red()); }
                TEST(Shop, Blue) { EXPECT_EQ(1, blue()); }
                """));

        Assert.Equal(["Shop.Adds", "Shop.Counts"], Tests(tree, "commands.def", "cpp:commands.def:COMMAND(add)"));
        Assert.Equal(["Shop.Red"], Tests(tree, "flags.hpp", "cpp:flags.hpp:FLAG(red)"));
        Assert.Equal(["Shop.Blue", "Shop.Red"], Tests(tree, "flags.hpp", "cpp:flags.hpp:HELD(one)"));
    }

    /// <summary>A list of plain names, which its reader takes for variables, is the text of the table or the enumeration that includes it: a line more chooses the tests of it, and of each constant; so does a function it names.</summary>
    [Theory]
    [InlineData("def")]
    [InlineData("inl")]
    public void AListOfPlainNames_IsTheTextOfWhatIncludesItWithinItself(string ending)
    {
        (string Path, string Text)[] files =
        [
            ($"handlers.{ending}", "on_add,\non_sub,\n"),
            ($"codes.{ending}", "OP_ADD,\nOP_SUB,\n"),
            ("run.hpp", $"#pragma once\nenum Op {{\n#include \"codes.{ending}\"\n  OP_LAST\n}};\nint on_add();\nint on_sub();\nint on_mul();\nint run(int at);\nint other();\n"),
            ("run.cpp", $"#include \"run.hpp\"\nint on_add() {{ return 1; }}\nint on_sub() {{ return 2; }}\nint on_mul() {{ return 3; }}\nint other() {{ return 4; }}\nstatic int (*const table[])() = {{\n#include \"handlers.{ending}\"\n}};\nint run(int at) {{ return table[at](); }}\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../run.hpp"
                TEST(Shop, Runs) { EXPECT_EQ(1, run(0)); }
                TEST(Shop, Codes) { EXPECT_EQ(1, OP_SUB); }
                TEST(Shop, IsNone) { EXPECT_EQ(4, other()); }
                """),
        ];
        var before = AffectedTree.Of(files);

        Assert.Equal(["Shop.Runs"], Tests(before, "run.cpp", "cpp:on_add()"));
        Assert.Equal(["Shop.Runs"], After(0, "on_mul,\non_add,\non_sub,\n"));
        Assert.Equal(["Shop.Codes"], After(1, "OP_MUL,\nOP_ADD,\nOP_SUB,\n"));

        IEnumerable<string> After(int at, string text)
        {
            (string Path, string Text)[] changed = [.. files];
            changed[at].Text = text;
            var tree = before.With(changed);
            return tree.AffectedSince(before, [.. tree.ChangesSince(before)]).Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name).Order(StringComparer.Ordinal);
        }
    }

    /// <summary>An enumeration with no name is no node, so a list it includes is taken as its file is loaded, as is all of a list's file at a file's top: each constant after a line more has another value.</summary>
    [Theory]
    [InlineData("def", "ID(red)\nID(green)\n", "ID(red)\nID(amber)\nID(green)\n", "#define ID(name) name,\n")]
    [InlineData("def", "red,\ngreen,\n", "red,\namber,\ngreen,\n", "")]
    [InlineData("inl", "red,\ngreen,\n", "red,\namber,\ngreen,\n", "")]
    [InlineData("hpp", "red,\ngreen,\n", "red,\namber,\ngreen,\n", "")]
    public void AListWithinAnEnumerationWithNoName_IsWhatItsFileIsLoadedWith(string ending, string text, string changed, string macro)
    {
        (string Path, string Text)[] files =
        [
            ($"ids.{ending}", text),
            ("held.hpp", $"#pragma once\n{macro}enum : unsigned {{\n#include \"ids.{ending}\"\n  last\n}};\n"),
            ("tests/test.cpp", "#include <gtest/gtest.h>\n#include \"../held.hpp\"\nTEST(Shop, Green) { EXPECT_EQ(1u, green); }\n"),
        ];
        var before = AffectedTree.Of(files);
        files[0].Text = changed;
        files[1].Text += "inline unsigned named() { return amber; }\n";
        var tree = before.With(files);

        Assert.Equal(["Shop.Green"], tree.AffectedSince(before, [.. tree.ChangesSince(before).Where(change => change.Path == files[0].Path)]).Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name));
    }

    /// <summary>A test a macro of the project's own writes is its framework's to run, and nothing names it: changed, it chooses itself alone, though what registers itself by a macro chooses all its file is loaded with.</summary>
    [Fact]
    public void ATestAMacroOfTheProjectsOwnWrites_ChoosesItselfAlone()
    {
        (string Path, string Text)[] files =
        [
            ("my_test.hpp", "#pragma once\n#include <gtest/gtest.h>\n#define MY_TEST(suite, name) TEST(suite, name)\n#define REGISTERED(name) static int held_##name = 1;\n"),
            ("tests/cart.cpp", "#include \"../my_test.hpp\"\nREGISTERED(one)\nMY_TEST(Cart, Adds) {\n  EXPECT_EQ(1, 1);\n}\nMY_TEST(Cart, Takes) {\n  EXPECT_EQ(2, 2);\n}\n"),
        ];
        var before = AffectedTree.Of(files);
        files[1].Text = files[1].Text.Replace("EXPECT_EQ(1, 1)", "EXPECT_EQ(3, 3)", StringComparison.Ordinal);
        var tree = before.With(files);

        Assert.Equal(["cpp:tests/cart.cpp:MY_TEST(Cart, Adds)"], tree.AffectedSince(before, [.. tree.ChangesSince(before)]).Tests.Select(test => test.Id));
        Assert.Equal(2, tree.Affected("tests/cart.cpp", "cpp:tests/cart.cpp:REGISTERED(one)").Tests.Count);
    }

    /// <summary>
    /// A macro whose text changed chooses the tests of what uses it: a function, another macro's text, a condition within a function, a macro given it; and every test of what
    /// includes its file where a macro may join its name, or the file whose lines a condition on it chooses.
    /// </summary>
    [Theory]
    [InlineData("LIMIT 10", "LIMIT 11", "Direct Given Other Within")]
    [InlineData("LEVEL_debug 3", "LEVEL_debug 4", "Chosen Direct Given Joined None Other Passed Within")]
    [InlineData("TWICE(x) ((x) * 2)", "TWICE(x) ((x) * 3)", "Given Passed")]
    [InlineData("LARGE 1", "LARGE 0", "Chosen Direct")]
    [InlineData("UNUSED 1", "UNUSED 2", "Chosen Direct Given Joined None Other Passed Within")]
    public void AMacrosText_ChoosesTheTestsOfWhatUsesIt(string text, string changed, string tests)
    {
        (string Path, string Text)[] files =
        [
            ("limits.h", """
                #pragma once
                #define LIMIT 10
                #define OTHER (LIMIT + 1)
                #define LEVEL_debug 3
                #define LEVEL(x) LEVEL_##x
                #define TWICE(x) ((x) * 2)
                #define EACH(f) f(2)
                #define LARGE 1
                #define UNUSED 1

                """),
            ("use.hpp", """
                #pragma once
                #include "limits.h"
                inline int direct() { return LIMIT; }
                inline int other() { return OTHER; }
                inline int joined() { return LEVEL(debug); }
                inline int given() { return TWICE(LIMIT); }
                inline int passed() { return EACH(TWICE); }
                inline int none() { return 1; }
                inline int within() {
                #if LIMIT > 10
                  return 1;
                #else
                  return 0;
                #endif
                }

                """),
            ("chosen.hpp", "#pragma once\n#include \"limits.h\"\n#if LARGE\ninline int chosen() { return 1; }\n#else\ninline int chosen() { return 2; }\n#endif\n"),
            ("tests/use.cpp", """
                #include <gtest/gtest.h>
                #include "../use.hpp"
                TEST(Shop, Other) { EXPECT_EQ(11, other()); }
                TEST(Shop, Joined) { EXPECT_EQ(3, joined()); }
                TEST(Shop, Given) { EXPECT_EQ(20, given()); }
                TEST(Shop, Passed) { EXPECT_EQ(4, passed()); }
                TEST(Shop, Within) { EXPECT_EQ(0, within()); }
                TEST(Shop, None) { EXPECT_EQ(1, none()); }

                """),
            ("tests/chosen.cpp", """
                #include <gtest/gtest.h>
                #include "../chosen.hpp"
                TEST(Shop, Chosen) { EXPECT_EQ(1, chosen()); }
                TEST(Shop, Direct) { EXPECT_EQ(10, LIMIT); }

                """),
        ];
        var before = AffectedTree.Of(files);
        files[0].Text = files[0].Text.Replace($"#define {text}\n", $"#define {changed}\n", StringComparison.Ordinal);
        var tree = before.With(files);

        Assert.NotEqual(before.TextOf("limits.h"), tree.TextOf("limits.h"));

        Assert.Equal(tests.Split(' ').Select(test => $"Shop.{test}"), Chosen(before, tree));
    }

    /// <summary>
    /// A header's guard, which the header tests and another file may, is nothing the graph lacks: neither file bears a mark, no node of the header says it is dynamic, a change of the header or of a
    /// function of it is told with no doubt and chooses the tests of what it changed, and an answer about it may miss nothing.
    /// </summary>
    [Fact]
    public void AHeadersGuard_IsNoWantOfTheGraph()
    {
        var tree = AffectedTree.Of(
            ("guarded.hpp", "#ifndef GUARDED_HPP\n#define GUARDED_HPP\ninline int one() { return 1; }\ninline int two() { return 2; }\n#endif\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #ifndef GUARDED_HPP
                #include "../guarded.hpp"
                #endif
                TEST(Of, One) { EXPECT_EQ(1, one()); }
                TEST(Of, Two) { EXPECT_EQ(2, two()); }
                """));

        foreach (var path in (string[])["guarded.hpp", "tests/test.cpp"])
        {
            Assert.Empty(tree.Queries.ExtractOf(path)!.Dynamic);
            Assert.False(tree.Queries.Dynamic(path));
            Assert.Null(tree.Queries.UnsureOfFile(path));
            Assert.Empty(tree.Affected(path).Doubts);
        }

        var one = tree.Affected("guarded.hpp", "cpp:one()");

        Assert.Empty(one.Doubts);
        Assert.Equal(["Of.One"], one.Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name));
        Assert.Empty(tree.Queries.NotBound.Of(new("cpp") { Names = ["one"], Reached = ["cpp:one()"], MayRead = _ => true }));
        Assert.Empty(tree.Queries.NotBound.Of(new("cpp") { Names = ["GUARDED_HPP"], MayRead = _ => true, IsNone = true }));
    }

    /// <summary>
    /// A guard's macro that has a text is what uses it is linked to, so a change of its value chooses the test that does; one of a file no reader of the graph reads is said to be none the graph holds.
    /// </summary>
    [Fact]
    public void AGuardsMacroThatHasAText_IsLinkedToWhatUsesIt()
    {
        var tree = AffectedTree.Of(
            ("users.hpp", "#ifndef MAX_USERS\n#define MAX_USERS 100\n#endif\n"),
            ("tests/test.cpp", """
                #include <gtest/gtest.h>
                #include "../users.hpp"
                static int most() { return MAX_USERS; }
                TEST(Of, Users) { EXPECT_EQ(100, most()); }
                TEST(Of, None) { EXPECT_EQ(1, 1); }
                """));

        Assert.Equal(["Of.Users"], Tests(tree, "users.hpp", "cpp:MAX_USERS"));
        Assert.Empty(tree.Queries.ExtractOf("tests/test.cpp")!.Dynamic);
    }

    /// <summary>What an answer says of macros some use of which is not told is read of their file once, however many of them it reaches.</summary>
    [Fact]
    public void TheUntoldUsesOfAFilesMacros_AreToldInWorkLinearInThem()
    {
        var steps = new[] { 20, 200 }.Select(count =>
        {
            var macros = Enumerable.Range(0, count).ToList();
            var queries = AffectedTree.Of(
                ("levels.hpp", $"#pragma once\n#define LEVEL(name) LEVEL_##name\n#define KEPT(name) 1\n{string.Concat(macros.Select(at => $"#define LEVEL_w{at} {at}\n"))}"),
                ("a.cpp", $"#include \"levels.hpp\"\nint all() {{ return {string.Join(" + ", macros.Select(at => $"KEPT(w{at})"))}; }}\n")).Queries;
            string[] reached = [.. macros.Select(at => $"cpp:LEVEL_w{at}")];

            Assert.All(reached, id => Assert.Single(queries.UntoldUses(id)));
            _ = queries.NotBound.Of(new("cpp") { Reached = reached, MayRead = _ => true });

            // Asked again of a view that keeps what it read.
            return DssHarness.Core.Work.Counted(() => Assert.StartsWith($"'LEVEL_w0' of levels.hpp (and {count - 1} macro(s) more): ", Assert.Single(queries.NotBound.Of(new("cpp") { Reached = reached, MayRead = _ => true })), StringComparison.Ordinal));
        }).ToList();

        Assert.InRange(steps[1], 1, steps[0] * 15);
    }

    /// <summary>What a compiler asks of the standard library for a coroutine, and one that gives nothing.</summary>
    private const string Coroutines = """
        namespace std {
        template <class R, class... A> struct coroutine_traits { using promise_type = typename R::promise_type; };
        template <class P = void> struct coroutine_handle;
        template <> struct coroutine_handle<void> { static coroutine_handle from_address(void*) noexcept { return {}; } };
        template <class P> struct coroutine_handle { static coroutine_handle from_address(void*) noexcept { return {}; } operator coroutine_handle<>() const noexcept { return {}; } };
        struct suspend_never { bool await_ready() noexcept { return true; } void await_suspend(coroutine_handle<>) noexcept {} void await_resume() noexcept {} };
        }
        struct Task {
          struct promise_type {
            Task get_return_object() { return {}; }
            std::suspend_never initial_suspend() noexcept { return {}; }
            std::suspend_never final_suspend() noexcept { return {}; }
            void return_void() {}
            void unhandled_exception() {}
          };
        };
        """;

    /// <summary>
    /// The constructor that copies a value is run where code copies one and writes no word of it - what a lambda holds of what is around it, what a handler catches, what a loop goes over, what braces are
    /// given - and a change of it chooses each such test, and none that names the value by reference.
    /// </summary>
    [Fact]
    public void ACopyNoWordSays_ChoosesTheTestsThatMakeIt()
    {
        (string Name, bool Runs, string Code)[] ways =
        [
            ("All", true, "TEST(All, Is) { Cart cart; auto size = [=] { return cart.size; }; size(); }"),
            ("Named", true, "TEST(Named, Is) { Cart cart; auto size = [cart] { return cart.size; }; size(); }"),
            ("Renamed", true, "TEST(Renamed, Is) { Cart cart; auto size = [held = cart] { return held.size; }; size(); }"),
            ("Unread", true, "TEST(Unread, Is) { Cart cart; auto size = [held = cart] { return 1; }; size(); }"),
            ("Within", true, "TEST(Within, Is) { Cart cart; auto size = [&] { return [=] { return cart.size; }(); }; size(); }"),
            ("Of", true, "template <class T> int sized() { T one; auto size = [=] { return one.size; }; return size(); }\nTEST(Of, Is) { sized<Cart>(); }"),
            ("Object", true, "struct Kept { Cart cart; int size() { return [*this] { return cart.size; }(); } };\nTEST(Object, Is) { Kept kept; kept.size(); }"),
            ("Caught", true, "TEST(Caught, Is) { try { throw 1; } catch (Cart cart) { (void)cart; } catch (int) { } }"),
            ("Looped", true, "TEST(Looped, Is) { Cart carts[2]; for (Cart cart : carts) { (void)cart; } }"),
            ("Passed", true, "static int taken(Cart cart) { return cart.size; }\nTEST(Passed, Is) { Cart cart; taken(cart); }"),
            ("Thrown", true, "TEST(Thrown, Is) { Cart cart; try { throw cart; } catch (const Cart&) { } }"),
            ("Braced", true, "struct Row { Cart cart; };\nTEST(Braced, Is) { Cart cart; Row row{cart}; (void)row; }"),
            ("Kept", true, "static Task keep(Cart cart) { co_return; }\nTEST(Kept, Is) { keep(Cart()); }"),
            ("Moved", true, "template <class T> Task move(T one) { co_return; }\nTEST(Moved, Is) { move<Cart>(Cart()); }"),
            ("Run", true, "TEST(Run, Is) { auto run = [](Cart cart) -> Task { co_return; }; run(Cart()); }"),
            ("Parted", true, "struct Two { Cart cart; int count; };\nTEST(Parted, Is) { auto [cart, count] = Two(); auto size = [=] { return cart.size; }; size(); }"),
            ("Seen", false, "TEST(Seen, Is) { Cart cart; auto size = [&] { return cart.size; }; size(); }"),
            ("Pointed", false, "TEST(Pointed, Is) { Cart cart; auto size = [&cart] { return cart.size; }; size(); }"),
            ("Own", false, "TEST(Own, Is) { auto size = [=] { Cart cart; return cart.size; }; size(); }"),
            ("Handled", false, "TEST(Handled, Is) { try { throw 1; } catch (const Cart& cart) { (void)cart; } catch (int) { } }"),
            ("Gone", false, "TEST(Gone, Is) { Cart carts[2]; for (Cart& cart : carts) { (void)cart; } }"),
        ];
        var tree = AffectedTree.Of(
            ("cart.hpp", "#pragma once\nstruct Cart {\n  int size;\n  Cart();\n  Cart(const Cart& other);\n};\n"),
            ("cart.cpp", "#include \"cart.hpp\"\nCart::Cart() { size = 0; }\nCart::Cart(const Cart& other) { size = other.size; }\n"),
            ("tests/test.cpp", $"#include <gtest/gtest.h>\n#include \"../cart.hpp\"\n{Coroutines}\n{string.Join('\n', ways.Select(way => way.Code))}\n"));

        Assert.Equal(string.Join(' ', ways.Where(way => way.Runs).Select(way => $"{way.Name}.Is").Order(StringComparer.Ordinal)), string.Join(' ', Tests(tree, "cart.cpp", "cpp:Cart.Cart(const Cart&)")));
    }

    /// <summary>A macro another joins the name of, where no thing of the code stands for it, chooses every test of what includes its file, though another use of it is told.</summary>
    [Theory]
    [InlineData("ENABLE_JIT 1", "ENABLE_JIT 0", "#define ENABLE(name) ENABLE_##name", "inline int joined() {\n#if ENABLE(JIT)\n  return 1;\n#else\n  return 2;\n#endif\n}", "ENABLE_JIT")]
    [InlineData("TYPE_small short", "TYPE_small char", "#define TYPE(name) TYPE_##name", "struct Header { TYPE(small) size; };\ninline int joined() { return sizeof(Header); }", "sizeof(TYPE_small)")]
    [InlineData("NAME_debug \"debug\"", "NAME_debug \"trace\"", "#define NAME(name) NAME_##name", "inline const char *joined() { return \"a \" NAME(debug); }", "NAME_debug[0]")]
    [InlineData("ALIGN_big 16", "ALIGN_big 32", "#define ALIGN(name) ALIGN_##name", "struct alignas(ALIGN(big)) Header { int size; };\ninline int joined() { return sizeof(Header); }", "ALIGN_big")]
    [InlineData("LEVEL_debug 3", "LEVEL_debug 4", "#define LEVEL(name) LEVEL_##name\n#define PICK LEVEL", "inline int joined() { return PICK(debug); }", "LEVEL_debug")]
    public void AMacroWhoseNameAnotherJoins_ChoosesTheTestsOfAllThatIncludesItsFile(string text, string changed, string joining, string joined, string direct)
        => Assert.Equal(
            ["Shop.Direct", "Shop.Joined"],
            ChosenOf($"#define {text}\n", $"#define {changed}\n", $"{joining}\n{joined}\ninline int direct() {{ return {direct}; }}\n", "TEST(Shop, Joined) { (void)joined(); EXPECT_EQ(1, 1); }\nTEST(Shop, Direct) { EXPECT_EQ(1, direct()); }\n"));

    /// <summary>Of several declarations on one line, the one a macro's name stands in is the one that uses it; and each a line's type is of.</summary>
    [Theory]
    [InlineData("SMALL", "enum Size { Small = SMALL, Large = LARGE };", "Small", "Large", "First")]
    [InlineData("LARGE", "enum Size { Small = SMALL, Large = LARGE };", "Small", "Large", "Second")]
    [InlineData("SMALL", "inline int small() { return SMALL; } inline int large() { return LARGE; }", "small()", "large()", "First")]
    [InlineData("SMALL", "static const int small = SMALL, large = 2;", "small", "large", "First Second")]
    [InlineData("LARGE", "static const int small = SMALL, large = LARGE;", "small", "large", "Second")]
    public void AMacro_IsUsedByTheDeclarationOfItsLineThatHoldsIt(string macro, string code, string first, string second, string tests)
        => Assert.Equal(
            tests.Split(' ').Select(test => $"Shop.{test}"),
            ChosenOf("#define SMALL 1\n#define LARGE 5\n", $"#define SMALL {(macro == "SMALL" ? "3" : "1")}\n#define LARGE {(macro == "LARGE" ? "6" : "5")}\n", $"{code}\n", $"TEST(Shop, First) {{ EXPECT_EQ(1, {first}); }}\nTEST(Shop, Second) {{ EXPECT_EQ(1, {second}); }}\n"));

    /// <summary>A constant with no value of its own is one more than the one before it: what changes that one, comes before it or goes changes it, up to the next with a value of its own.</summary>
    [Theory]
    [InlineData("First = BASE, Second, Third, Own = 7, After", "First = BASE, Second, Third, Own = 7, After", "BASE 200")]
    [InlineData("First = 100, Second, Third, Own = 7, After", "First = 101, Second, Third, Own = 7, After", "BASE 100")]
    [InlineData("First = 100, Second, Third, Own = 7, After", "First = 100, Between, Second, Third, Own = 7, After", "BASE 100")]
    [InlineData("First = 100, Between, Second, Third, Own = 7, After", "First = 100, Second, Third, Own = 7, After", "BASE 100")]
    public void AConstantCountedOn_ChangesWithTheOneBeforeIt(string was, string constants, string macro)
        => Assert.Equal(
            ["Shop.Second", "Shop.Third"],
            ChosenOf("#define BASE 100\n", $"#define {macro}\n", Of(was), "TEST(Shop, Second) { EXPECT_EQ(1, Second); }\nTEST(Shop, Third) { EXPECT_EQ(1, Third); }\nTEST(Shop, Own) { EXPECT_EQ(7, Own); }\nTEST(Shop, After) { EXPECT_EQ(8, After); }\n", Of(constants)));

    private static string Of(string constants) => $"enum Code {{\n{string.Join('\n', constants.Split(", ").Select(one => $"  {one},"))}\n}};\n";

    /// <summary>A macro a header outside the graph names, as a system's asks what a tree defines for it, chooses every test of what includes its file, though a use in the tree is told.</summary>
    [Fact]
    public void AMacroAHeaderOutsideTheGraphReads_ChoosesTheTestsOfAllThatIncludesItsFile()
        => Assert.Equal(
            ["Shop.Direct", "Shop.Outside"],
            ChosenOf("#define NDEBUG 1\n", "#define NDEBUG 2\n", "#include <assert.h>\ninline int outside() { assert(1); return 1; }\ninline int direct() { return NDEBUG; }\n", "TEST(Shop, Outside) { EXPECT_EQ(1, outside()); }\nTEST(Shop, Direct) { EXPECT_EQ(1, direct()); }\n"));

    /// <summary>The tests chosen where the header of macros <paramref name="macros"/> becomes <paramref name="changed"/>, under code that includes it, itself changed to <paramref name="then"/> where that is given.</summary>
    private static IEnumerable<string> ChosenOf(string macros, string changed, string code, string tests, string? then = null)
    {
        (string Path, string Text)[] files =
        [
            ("config.h", $"#pragma once\n{macros}"),
            ("use.hpp", $"#pragma once\n#include \"config.h\"\n{code}"),
            ("tests/use.cpp", $"#include <gtest/gtest.h>\n#include \"../use.hpp\"\n{tests}"),
        ];
        var before = AffectedTree.Of(files);
        files[0].Text = $"#pragma once\n{changed}";
        files[1].Text = $"#pragma once\n#include \"config.h\"\n{then ?? code}";

        return Chosen(before, before.With(files));
    }

    /// <summary>A macro that comes or goes chooses every test of what includes its file, for a condition may ask whether it is defined, which clang tells of none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMacroThatComesOrGoes_ChoosesTheTestsOfAllThatIncludesItsFile(bool goes)
    {
        const string Without = "#pragma once\n#define LIMIT 1\n";
        const string With = Without + "#define FAST 1\n";
        (string Path, string Text)[] files =
        [
            ("limits.h", goes ? With : Without),
            ("use.hpp", "#pragma once\n#include \"limits.h\"\n#ifdef FAST\ninline int asked() { return 1; }\n#else\ninline int asked() { return 2; }\n#endif\ninline int within() {\n#if FAST\n  return 1;\n#else\n  return 0;\n#endif\n}\n"),
            ("tests/use.cpp", "#include <gtest/gtest.h>\n#include \"../use.hpp\"\nTEST(Shop, Asked) { EXPECT_EQ(1, asked()); }\nTEST(Shop, Within) { EXPECT_EQ(1, within()); }\n"),
        ];
        var before = AffectedTree.Of(files);
        files[0].Text = goes ? Without : With;

        Assert.Equal(["Shop.Asked", "Shop.Within"], Chosen(before, before.With(files)));
    }

    /// <summary>The tests the changes from <paramref name="before"/> to <paramref name="tree"/> choose, by name.</summary>
    private static IEnumerable<string> Chosen(AffectedTree before, AffectedTree tree)
        => tree.AffectedSince(before, [.. tree.ChangesSince(before)]).Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name).Order(StringComparer.Ordinal);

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

    private const string BoxFields = "int spare; int side; char mark;";

    /// <summary>
    /// How a type's value lies in memory is code of the type, which no name of a field says: a field put in, taken out, moved or
    /// given another type is followed to each test that makes a value by its order, asks its size or a field's place, or holds
    /// it in an array or in another type, in the header that declares it and in a source of its own.
    /// </summary>
    [Theory]
    [InlineData(false, "int depth; int spare; int side; char mark;", false)]
    [InlineData(false, "int spare; int side; char mark; int depth;", false)]
    [InlineData(false, "int side; char mark;", false)]
    [InlineData(false, "int side; int spare; char mark;", true)]
    [InlineData(false, "long long spare; int side; char mark;", true)]
    [InlineData(true, "int depth; int spare; int side; char mark;", false)]
    [InlineData(true, "int spare; int side; char mark; int depth;", false)]
    [InlineData(true, "int side; char mark;", false)]
    [InlineData(true, "int side; int spare; char mark;", true)]
    [InlineData(true, "long long spare; int side; char mark;", true)]
    public void AFieldOfAType_ChoosesEachTestOfTheTypesOrderOrSize(bool inSource, string now, bool parts)
    {
        const string Type = "struct Box { " + BoxFields + " };\nstruct Crate { Box box; int last; };\ninline Box make() { return {1, 2}; }\ninline unsigned long size() { return sizeof(Box); }\n";
        (string Name, string Body)[] uses =
        [
            ("Braces", "Box box{1, 2}; EXPECT_EQ(2, box.side);"), ("Equals", "Box box = {1, 2}; EXPECT_EQ(2, box.side);"), ("Made", "EXPECT_EQ(2, make().side);"),
            ("SizeOfType", "EXPECT_EQ(12u, sizeof(Box));"), ("SizeOfValue", "Box box; EXPECT_EQ(12u, sizeof(box));"), ("SizeCalled", "EXPECT_EQ(12u, size());"),
            ("Alignment", "EXPECT_EQ(4u, alignof(Box));"), ("FieldAfter", "EXPECT_EQ(8u, __builtin_offsetof(Box, mark));"),
            ("Array", "Box all[2] = {{1, 2}, {3, 4}}; EXPECT_EQ(4, all[1].side);"), ("ArraySize", "EXPECT_EQ(24u, sizeof(Box[2]));"),
            ("Holder", "Crate crate{{1, 2}, 3}; EXPECT_EQ(3, crate.last);"), ("HolderSize", "EXPECT_EQ(16u, sizeof(Crate));"),

            // As many names as the type has fields, or it does not compile.
            .. parts ? [("Parts", "auto [one, two, three] = Box{1, 2}; EXPECT_EQ(2, two);")] : ((string, string)[])[],
        ];
        var tests = string.Concat(uses.Select(use => $"TEST(Uses, {use.Name}) {{ {use.Body} }}\n")) + "TEST(Other, Is) { EXPECT_EQ(1, 1); }\n";
        (string Path, string Text)[] files = inSource
            ? [("tests/box_test.cpp", "#include <gtest/gtest.h>\n" + Type + tests)]
            : [("box.hpp", "#pragma once\n" + Type), ("tests/box_test.cpp", "#include <gtest/gtest.h>\n#include \"../box.hpp\"\n" + tests)];

        Assert.Equal(uses.Select(use => $"Uses.{use.Name}").Order(StringComparer.Ordinal), ChosenBy(files, BoxFields, now));
    }

    /// <summary>What a type's layout goes through chooses the tests of its order and size as a field of it does, and what is no layout does not.</summary>
    [Theory]
    [InlineData("a name of a field's type", "using Side = int;\nstruct Box { Side side; };\n", "using Side = int;", "using Side = long long;", true)]
    [InlineData("a name of a name", "typedef int Deep;\ntypedef Deep Side;\nstruct Box { Side side; };\n", "typedef int Deep;", "typedef long long Deep;", true)]
    [InlineData("what an enumeration is of", "enum class Side : int { One };\nstruct Box { Side side; };\n", "Side : int", "Side : long long", true)]
    [InlineData("a field of its base", "struct Base { int one; };\nstruct Box : Base { int side; };\n", "int one;", "int one; int two;", true)]
    [InlineData("its base", "struct Base { int one; };\nstruct Box { int side; };\n", "struct Box {", "struct Box : Base {", true)]
    [InlineData("a field of a field's type", "struct Inner { int one; };\nstruct Outer { Inner inner; };\nstruct Box { Outer outer; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of an array's type", "struct Inner { int one; };\nstruct Box { Inner inner[2]; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of a virtual base's base", "struct Inner { int one; };\nstruct Base : Inner { int two; };\nstruct Box : virtual Base { int side; };\n", "int one;", "int one; int more;", true)]
    [InlineData("a base made virtual", "struct Base { int one; };\nstruct Box : Base { int side; };\n", "struct Box : Base", "struct Box : virtual Base", true)]
    [InlineData("a type given final", "struct Box { int side; };\n", "struct Box {", "struct Box final {", true)]
    [InlineData("a first field", "struct Box { };\n", "{ }", "{ int side; }", true)]
    [InlineData("the last field out", "struct Box { int side; };\n", "{ int side; }", "{ }", true)]
    [InlineData("a field of a union", "union Box { int side; };\n", "int side;", "int side; long long wide;", true)]
    [InlineData("a field put into the union beside it", "struct Box { union { int one; }; int side; };\n", "int one; }; int side;", "int one; int side; };", true)]
    [InlineData("a width", "struct Box { unsigned one : 3; unsigned side : 3; };\n", "side : 3", "side : 31", true)]
    [InlineData("a width of no name put elsewhere", "struct Box { unsigned one : 3; unsigned : 0; unsigned two : 3; unsigned three : 3; };\n", "unsigned : 0; unsigned two : 3; unsigned three : 3;", "unsigned two : 3; unsigned three : 3; unsigned : 0;", true)]
    [InlineData("an alignment of a field", "struct Box { int side; };\n", "int side;", "alignas(16) int side;", true)]
    [InlineData("an alignment of the type", "struct Box { int side; };\n", "struct Box", "struct alignas(16) Box", true)]
    [InlineData("a bound", "struct Box { int side[2]; };\n", "side[2]", "side[3]", true)]
    [InlineData("a constant in a bound", "constexpr int Sides = 2;\nstruct Box { int side[Sides]; };\n", "Sides = 2", "Sides = 3", true)]
    [InlineData("a macro in a bound", "#define SIDES 2\nstruct Box { int side[SIDES]; };\n", "SIDES 2", "SIDES 3", true)]
    [InlineData("a constant in a type of no name written in it", "constexpr int Sides = 2;\nstruct Box { struct { int side[Sides]; } in; };\n", "Sides = 2", "Sides = 3", true)]
    [InlineData("a field of a type of no name written in it", "struct Box { struct { int side; } in; };\n", "int side;", "int side; int more;", true)]
    [InlineData("a field of a type written in it", "struct Box { struct In { int side; } in; };\n", "int side;", "int side; int more;", true)]
    [InlineData("a field of what a type written in it holds", "struct Inner { int one; };\nstruct Box { struct In { Inner one; } in; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a type of two names holds", "struct Inner { int one; };\ntypedef struct Tag { Inner one; } Box;\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a marked type of two names holds", "struct Inner { int one; };\ntypedef struct __attribute__((packed)) Tag { Inner one; } Box;\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a type marked behind it holds", "struct Inner { int one; };\n#define PACKED __attribute__((packed))\ntypedef struct Tag { Inner one; } PACKED Box;\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a type marked by a macro holds", "struct Inner { int one; };\n#define PACKED __attribute__((packed))\nstruct Box { struct PACKED In { Inner one; } in; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of a type written in another of one name", "struct Box { struct Of { int side; } of; };\nstruct Case { struct Of { int lid; } of; };\n", "int lid;", "int lid; int more;", false)]
    [InlineData("a field of a type of two names", "typedef struct Tag { int side; } Box;\n", "int side;", "int side; int more;", true)]
    [InlineData("a bound of a name past ASCII", "constexpr int Gr\u00f6\u00dfe = 2;\nstruct Box { int side[Gr\u00f6\u00dfe]; };\n", "= 2", "= 3", true)]
    [InlineData("a constexpr function in a bound", "constexpr int sides() { return 2; }\nstruct Box { int side[sides()]; };\n", "return 2", "return 3", true)]
    [InlineData("a constant in a width", "constexpr int Wide = 2;\nstruct Box { unsigned side : Wide; };\n", "Wide = 2", "Wide = 3", true)]
    [InlineData("a size in a bound", "struct Inner { int one; };\nstruct Box { char side[sizeof(Inner)]; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what it points to", "struct Inner { int one; };\nstruct Box { Inner *inner; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of an array of pointers", "struct Inner { int one; };\nstruct Box { Inner *all[2]; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of a pointer to an array", "struct Inner { int one; };\nstruct Box { Inner (*all)[4]; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of a pointer to an array of a type written there", "struct Box { struct In { int one; } (*all)[4]; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of a function that is given one", "struct Inner { int one; };\nstruct Box { void (*run)(Inner one); };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of a function that gives one", "struct Inner { int one; };\nstruct Box { Inner (*make)(void); };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of an array of the name of its type", "struct Inner { int one; };\nstruct Box { Inner Inner[2]; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of an alignment", "struct Inner { int one; };\nstruct Box { alignas(Inner) char side; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of a width measured", "struct Inner { int one; };\nstruct Box { unsigned side : sizeof(Inner); };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what it refers to", "struct Inner { int one; };\nstruct Box { Inner &inner; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a constant a field is given, which a value is made with", "constexpr int Side = 2;\nstruct Box { int side = Side; };\n", "Side = 2", "Side = 3", true)]
    [InlineData("a template's field", "template <typename T> struct Of { T one; };\nusing Box = Of<int>;\n", "T one;", "T one; T two;", true)]
    [InlineData("a field of what a name of its type is of", "struct Inner { int one; };\nusing Side = Inner;\nstruct Box { Side side; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a name of a pointer is of", "struct Inner { int one; };\nusing Side = Inner *;\nstruct Box { Side side; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a size in a name of an array", "struct Inner { int one; };\nusing Side = char[sizeof(Inner)];\nstruct Box { Side side; };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a base's name is of", "struct Inner { int one; };\nusing Side = Inner;\nstruct Box : Side { };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a base's template holds", "struct Inner { int one; };\ntemplate <typename T> struct Of { T one; };\nstruct Box : Of<Inner> { };\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of what a base's template points to", "struct Inner { int one; };\ntemplate <typename T> struct Of { T *one; };\nstruct Box : Of<Inner> { };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of what a name of a list is of", "struct Inner { int one; };\n#include <vector>\nusing Side = std::vector<Inner>;\nstruct Box { Side side; };\n", "int one;", "int one; int two;", false)]
    [InlineData("a field of what a template is of", "struct Inner { int one; };\ntemplate <typename T> struct Of { T one; };\nusing Box = Of<Inner>;\n", "int one;", "int one; int two;", true)]
    [InlineData("a field of a specialization", "template <typename T> struct Of { T one; };\ntemplate <> struct Of<int> { int one; };\nusing Box = Of<int>;\n", "struct Of<int> { int one; }", "struct Of<int> { int one; int two; }", true)]
    [InlineData("a first virtual function", "struct Box { int side; int area() { return 1; } };\n", "int area()", "virtual int area()", true)]
    [InlineData("a virtual function put in", "struct Box { int side; };\n", "int side;", "int side; virtual int area() { return 1; }", true)]
    [InlineData("a field's name", "struct Box { int side; };\n", "int side;", "int edge;", true)]
    [InlineData("a comment and a line", "struct Box { int side; int edge; };\n", "int side; int edge;", "int side; // the side\n  int edge;", false)]
    [InlineData("two fields written as one", "struct Box { int side; int edge; };\n", "int side; int edge;", "int side, edge;", false)]
    [InlineData("a function that is not virtual", "struct Box { int side; };\n", "int side;", "int side; int area() { return 1; }", false)]
    [InlineData("a static field", "struct Box { int side; };\n", "int side;", "int side; static int all;", false)]
    public void WhatATypesLayoutGoesThrough_ChoosesTheTestsOfItsSize(string what, string type, string was, string now, bool chosen)
    {
        string[] uses = ["Array", "Size"];
        const string Tests = "TEST(Uses, Array) { EXPECT_EQ(8u, sizeof(Box[2])); }\nTEST(Uses, Size) { EXPECT_EQ(4u, sizeof(Box)); }\nTEST(Other, Is) { EXPECT_EQ(1, 1); }\n";
        var chose = ChosenBy([("box.hpp", "#pragma once\n" + type), ("tests/box_test.cpp", "#include <gtest/gtest.h>\n#include \"../box.hpp\"\n" + Tests)], was, now);

        Assert.True((chosen ? uses.Select(use => $"Uses.{use}") : []).SequenceEqual(chose), $"{what}: chose {string.Join(' ', chose)}");
    }

    /// <summary>
    /// A field put into a type is nothing to code that only names the type, points to one or names its fields, whose compiler finds each wherever it lies; it is something to what asks a
    /// size, gives the fields by their order or reads the bytes, through a function, a holder, a template of the tree's and one of a library's.
    /// </summary>
    [Theory]
    [InlineData("one made with no value", "Box box; box.side = 1; EXPECT_EQ(1, box.side);", false)]
    [InlineData("one made empty", "Box box{}; EXPECT_EQ(0, box.side);", false)]
    [InlineData("one made zero", "Box box = {0}; EXPECT_EQ(0, box.side);", false)]
    [InlineData("a pointer handed on", "Box box; box.side = 1; EXPECT_EQ(1, side(&box));", false)]
    [InlineData("a pointer cast from one to nothing", "Box box; box.side = 1; void *any = &box; EXPECT_EQ(1, ((Box *)any)->side);", true)]
    [InlineData("a copy", "Box box; box.side = 1; Box other = box; Box third{box}; EXPECT_EQ(other.side, third.side);", false)]
    [InlineData("the size of a pointer", "EXPECT_EQ(8u, wide());", false)]
    [InlineData("a holder's own field", "Crate crate; crate.last = 1; EXPECT_EQ(1, crate.last);", false)]
    [InlineData("each field named", "Box box{.side = 1}; EXPECT_EQ(1, box.side);", false)]
    [InlineData("a template that asks nothing", "Box box; box.side = 1; EXPECT_EQ(1, same(box).side);", false)]
    [InlineData("the size of a value", "Box *box = nullptr; EXPECT_EQ(4u, sizeof(*box));", true)]
    [InlineData("the size of a holder", "EXPECT_EQ(8u, sizeof(Crate));", true)]
    [InlineData("a holder by its order", "Crate crate{{}, 2}; EXPECT_EQ(2, crate.last);", true)]
    [InlineData("what is built on it", "EXPECT_EQ(8u, sizeof(Lid));", true)]
    [InlineData("a function that asks", "Box box; EXPECT_EQ(4u, bytes(&box));", true)]
    [InlineData("a template that asks", "Box box; EXPECT_EQ(4u, size(box));", true)]
    [InlineData("its bytes", "Box box; box.side = 0; EXPECT_EQ(0, *(char *)&box);", true)]
    [InlineData("another's bytes as its own", "int all[4] = {}; EXPECT_EQ(0, reinterpret_cast<Box *>(all)->side);", true)]
    [InlineData("a field of a union it is in", "Either either; either.raw[0] = 1; EXPECT_EQ(1, either.raw[0]);", true)]
    [InlineData("its bytes by way of a pointer to nothing", "Box box; box.side = 0; EXPECT_EQ(0, static_cast<const unsigned char *>(static_cast<const void *>(&box))[0]);", true)]
    [InlineData("a pointer to nothing kept and read", "Box box; box.side = 0; const void *any = &box; EXPECT_EQ(0, *static_cast<const char *>(any));", true)]
    [InlineData("bytes compared by a count", "Box one, other; one.side = other.side = 1; EXPECT_EQ(0, memcmp(&one, &other, 4));", true)]
    [InlineData("bytes copied by a count", "Box box; box.side = 1; int raw = 0; memcpy(&raw, &box, 4); EXPECT_EQ(1, raw);", true)]
    [InlineData("bytes a library gives", "Box box; box.side = 0; EXPECT_EQ(4u, std::as_bytes(std::span(&box, 1)).size()); /* co_return */", true)]
    [InlineData("a pointer freed", "Box *box = nullptr; free(box); EXPECT_TRUE(box == nullptr);", false)]
    [InlineData("what a library answers of its shape", "EXPECT_TRUE(std::is_trivially_copyable_v<Box>);", true)]
    [InlineData("what a library's class answers of its shape", "EXPECT_FALSE(std::is_empty<Box>::value);", true)]
    [InlineData("a value that is an answer of its shape", "EXPECT_FALSE(std::is_empty<Box>{}());", true)]
    [InlineData("its alignment by a library", "EXPECT_EQ(4u, std::alignment_of_v<Box>);", true)]
    [InlineData("a comparison a friend asks for", "Box one, other; one.side = other.side = 1; EXPECT_TRUE(one == other); /* co_return */", true)]
    [InlineData("a comparison a friend asks for, of ones it is given", "const Box *one = nullptr, *other = nullptr; EXPECT_TRUE(one == other || *one == *other); /* co_return */", true)]
    [InlineData("a comparison a friend asks for, unlike", "const Box *one = nullptr, *other = nullptr; EXPECT_TRUE(one == other || *one != *other); /* co_return */", true)]
    [InlineData("a comparison a friend asks for, in the header", "const Box *one = nullptr, *other = nullptr; EXPECT_TRUE(one == other || alike(*one, *other)); /* co_return */", true)]
    [InlineData("a comparison a friend asks for, in a template", "const Box *one = nullptr, *other = nullptr; EXPECT_TRUE(one == other || matched(*one, *other)); /* co_return */", true)]
    [InlineData("one made where the header compares it", "Box box; box.side = 1; EXPECT_EQ(1, side(&box)); /* co_return */", false)]
    [InlineData("a holder's own comparison asked for", "Even one, other; one.box.side = other.box.side = 1; EXPECT_TRUE(one == other); /* co_return */", true)]
    [InlineData("a field of one that may be compared", "Box one; one.side = 1; EXPECT_EQ(1, one.side); /* co_return */", false)]
    [InlineData("a template that asks of an array of it", "EXPECT_EQ(8u, pair<Box>());", true)]
    [InlineData("a template that asks of a library's holder of it", "EXPECT_EQ(8u, twice<Box>());", true)]
    [InlineData("a template that aligns by it", "EXPECT_EQ(0, aligned<Box>());", true)]
    [InlineData("the size of what holds a list", "EXPECT_TRUE(sizeof(Shelf) > 0);", false)]
    [InlineData("the size of what holds a library's holder", "EXPECT_EQ(12u, sizeof(Row));", true)]
    [InlineData("the size of what holds a template of its bytes", "EXPECT_EQ(8u, sizeof(Kept));", true)]
    [InlineData("an alignment in a function", "alignas(Box) char raw[4] = {}; EXPECT_EQ(0, raw[0]);", true)]
    [InlineData("copies a list holds", "Box box; box.side = 1; std::vector<Box> all; all.push_back(box); all.resize(3); EXPECT_EQ(3u, all.size());", false)]
    [InlineData("copies a table holds", "std::map<int, Box> all; all[1].side = 1; auto other = all; EXPECT_EQ(1u, other.size());", false)]
    [InlineData("the size of a library's holder", "EXPECT_EQ(8u, sizeof(std::array<Box, 2>));", true)]
    [InlineData("the size of one that may hold none", "EXPECT_EQ(8u, sizeof(std::optional<Box>));", true)]
    [InlineData("the size of a template of its bytes", "EXPECT_EQ(4u, sizeof(Raw<Box>));", true)]
    [InlineData("the size of what holds a template that points", "EXPECT_EQ(8u, sizeof(Pointing));", false)]
    [InlineData("a holder's own field compared", "Same one, other; one.box.side = other.box.side = 1; EXPECT_TRUE(one.last == other.last);", false)]
    public void WhatOnlyNamesAType_DoesNotGoByItsLayout(string what, string body, bool chosen)
    {
        const string Types = "#pragma once\n#include <array>\n#include <cstdlib>\n#include <cstring>\n#include <map>\n#include <optional>\n#include <type_traits>\n#include <vector>\n#if __cplusplus >= 202002L\n#include <compare>\n#include <span>\n#endif\ntemplate <typename T> struct Raw { alignas(T) unsigned char bytes[sizeof(T)]; };\ntemplate <typename T> struct Points { T *one; };\nstruct Box { int side;\n#if __cplusplus >= 202002L\n  friend bool operator==(const Box &, const Box &) = default;\n#endif\n};\nstruct Shelf { std::vector<Box> all; };\nstruct Pointing { Points<Box> one; };\nstruct Row { std::array<Box, 2> two; int last; };\nstruct Kept { Raw<Box> raw; int last; };\nstruct Crate { Box box; int last; };\nstruct Same { Box box; int last; };\nstruct Lid : Box { int over; };\nunion Either { Box box; int raw[4]; };\n"
            + "inline int side(const Box *box) { return box->side; }\ninline unsigned long bytes(const Box *box) { return sizeof *box; }\ninline unsigned long wide() { return sizeof(Box *); }\n"
            + "#if __cplusplus >= 202002L\nstruct Even { Box box; bool operator==(const Even &) const = default; };\ninline bool alike(const Box &one, const Box &other) { return one == other; }\n#endif\ntemplate <typename T> bool matched(const T &one, const T &other) { return one == other; }\n"
            + "template <typename T> unsigned long pair() { return sizeof(T[2]); }\ntemplate <typename T> unsigned long twice() { return sizeof(std::array<T, 2>); }\ntemplate <typename T> int aligned() { alignas(T) char raw[8] = {}; return raw[0]; }\n"
            + "template <typename T> T same(T one) { return one; }\ntemplate <typename T> unsigned long size(const T &) { return sizeof(T); }\n";
        var ways = new List<string>();
        var chose = ChosenBy([("box.hpp", Types), ("tests/box_test.cpp", $"#include <gtest/gtest.h>\n#include \"../box.hpp\"\nTEST(Uses, It) {{ {body} }}\nTEST(Other, Is) {{ EXPECT_EQ(1, 1); }}\n")], "struct Box { int side;", "struct Box { int side; int more;", ways);

        Assert.True((chosen ? ["Uses.It"] : Array.Empty<string>()).SequenceEqual(chose), $"{what}: chose {string.Join(' ', chose)}: {string.Join(' ', ways)}");
    }

    /// <summary>
    /// Who compares two values by a comparison a friend asks the compiler for runs the comparison of each field and base that one calls, though no code says so: a change of that one's body alone, in a file of its own, chooses it, and no test that only makes a value.
    /// </summary>
    [Theory]
    [InlineData("a field's", "struct Out { In in; friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("a field's, asked for unlike", "struct Out { In in; friend bool operator==(const Out &, const Out &) = default; };", "one != other", true)]
    [InlineData("a base's", "struct Out : In { friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("one within another", "struct Mid { In in; friend bool operator==(const Mid &, const Mid &) = default; }; struct Out { Mid mid; friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("an order's", "struct Out { In in; friend auto operator<=>(const Out &, const Out &) = default; };", "one < other", true)]
    [InlineData("an order's by another", "struct Out { In in; friend auto operator<=>(const Out &, const Out &) = default; friend bool operator<(const Out &, const Out &) = default; };", "one < other", true)]
    [InlineData("in the header", "struct Out { In in; friend bool operator==(const Out &, const Out &) = default; }; inline bool alike(const Out &one, const Out &other) { return one == other; }", "alike(one, other)", true)]
    [InlineData("in a template", "struct Out { In in; friend bool operator==(const Out &, const Out &) = default; }; template <typename T> bool alike(const T &one, const T &other) { return one == other; }", "alike(one, other)", true)]
    [InlineData("of a template's", "template <typename T> struct Some { T in; friend bool operator==(const Some &, const Some &) = default; }; using Out = Some<In>;", "one == other", true)]
    [InlineData("a field's of no class", "struct Out { Far far; friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("a field's friend's", "struct Out { Near near; friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("a friend's of the values' own", "using Out = Near;", "one == other", true)]
    [InlineData("a list's of the field's", "struct Out { std::vector<In> in; friend bool operator==(const Out &, const Out &) = default; };", "one == other", true)]
    [InlineData("none compared", "struct Out { In in; friend bool operator==(const Out &, const Out &) = default; }; inline bool alike(const Out &one, const Out &other) { return one == other; }", "&one != &other", false)]
    public void WhoComparesByAFriendsComparison_RunsThoseOfItsFields(string what, string types, string compared, bool chosen)
    {
        const string In = "#pragma once\n#include <compare>\nstruct In { int x = 1; bool operator==(const In &) const; std::strong_ordering operator<=>(const In &) const; };\nstruct Far { int y = 1; };\nbool operator==(const Far &, const Far &);\nstruct Near { int z = 1; friend bool operator==(const Near &, const Near &); };\n";
        const string Bodies = "#include \"in.hpp\"\nbool In::operator==(const In &other) const { return x == other.x; }\nstd::strong_ordering In::operator<=>(const In &other) const { return x <=> other.x; } /* co_return */\nbool operator==(const Far &one, const Far &other) { return one.y == other.y; }\nbool operator==(const Near &one, const Near &other) { return one.z == other.z; }\n";
        var (by, now) = compared.Contains('<', StringComparison.Ordinal) ? ("x <=> other.x", "this->x <=> other.x")
            : types.Contains("Far", StringComparison.Ordinal) ? ("one.y == other.y", "other.y == one.y") : types.Contains("Near", StringComparison.Ordinal) ? ("one.z == other.z", "other.z == one.z") : ("x == other.x", "this->x == other.x");
        var ways = new List<string>();
        var chose = ChosenBy(
            [
                ("in.cpp", Bodies), ("in.hpp", In), ("out.hpp", $"#pragma once\n#include <vector>\n#include \"in.hpp\"\n{types}\n"),
                ("tests/out_test.cpp", $"#include <gtest/gtest.h>\n#include \"../out.hpp\"\nTEST(Uses, It) {{ Out one, other; EXPECT_TRUE({compared}); }} /* co_return */\nTEST(Other, Is) {{ Out one; EXPECT_EQ(1, 1); }}\n"),
            ],
            by,
            now,
            ways);

        Assert.True((chosen ? ["Uses.It"] : Array.Empty<string>()).SequenceEqual(chose), $"{what}: chose {string.Join(' ', chose)}: {string.Join(' ', ways)}");
    }

    /// <summary>A type of no name but the one a typedef gives it, the common form of C, lies as any other does: what asks its size, or that of what holds it, is chosen, and what only names it is not.</summary>
    [Theory]
    [InlineData("box.h", "")]
    [InlineData("box.hpp", "")]
    [InlineData("box.h", "Tag ")]
    public void ATypeOfNoNameButATypedefs_LiesAsAnyOther(string header, string tag)
    {
        var ways = new List<string>();
        var chose = ChosenBy(
            [
                (header, $"#pragma once\ntypedef struct {tag}{{ int side; }} Box;\ntypedef struct {{ Box box; int last; }} Crate;\n"),
                ("tests/box_test.cpp", $"#include <gtest/gtest.h>\n#include \"../{header}\"\nTEST(Uses, Size) {{ EXPECT_EQ(4u, sizeof(Box)); }}\nTEST(Uses, Holder) {{ EXPECT_EQ(8u, sizeof(Crate)); }}\nTEST(Uses, Name) {{ Box box; box.side = 1; EXPECT_EQ(1, box.side); }}\n"),
            ],
            "int side; }",
            "int side; int more; }",
            ways);

        Assert.True(((string[])["Uses.Holder", "Uses.Size"]).SequenceEqual(chose), $"chose {string.Join(' ', chose)}: {string.Join(' ', ways)}");
    }

    /// <summary>The class a framework's macro writes for a test is built on its fixture and lies by all that holds, which nothing in the test goes by: the one that asks a size is chosen, and none beside it.</summary>
    [Fact]
    public void AFixtureThatHoldsAValue_IsNothingItsTestsGoByTheLayoutOf()
    {
        const string Tests = "#include <gtest/gtest.h>\n#include \"../box.hpp\"\nclass Uses : public testing::Test { protected: Crate crate; };\n"
            + "TEST_F(Uses, Named) { crate.last = 1; EXPECT_EQ(1, crate.last); }\nTEST_F(Uses, Sized) { EXPECT_EQ(8u, sizeof(crate)); }\n";
        var ways = new List<string>();
        var chose = ChosenBy([("box.hpp", "#pragma once\nstruct Box { int side; };\nstruct Crate { Box box; int last; };\n"), ("tests/box_test.cpp", Tests)], "int side; }", "int side; int more; }", ways);

        Assert.True(((string[])["Uses.Sized"]).SequenceEqual(chose), $"chose {string.Join(' ', chose)}: {string.Join(' ', ways)}");
    }

    /// <summary>What packs the types of a file is code outside them, of all the file is loaded with.</summary>
    [Fact]
    public void APackingAroundAType_IsCodeOfItsFile()
        => Assert.Equal(["Other.Is", "Uses.Size"], ChosenBy(
            [("box.hpp", "#pragma once\n#pragma pack(push, 8)\nstruct Box { char one; int side; };\n#pragma pack(pop)\n"), ("tests/box_test.cpp", "#include <gtest/gtest.h>\n#include \"../box.hpp\"\nTEST(Uses, Size) { EXPECT_EQ(8u, sizeof(Box)); }\nTEST(Other, Is) { EXPECT_EQ(1, 1); }\n")],
            "push, 8", "push, 1"));

    /// <summary>
    /// A constant of an enumeration that says no value is counted from those before it: one put before it, taken out before it
    /// or changed places with is a change of it, and chooses the test that names it alone; one before it that does not count for it is none.
    /// </summary>
    [Theory]
    [InlineData("enum Hue { Red, Green };", "Red, Green", "Red, Blue, Green", "Green")]
    [InlineData("enum Hue { Red, Green };", "Red, Green", "Green, Red", "Green Red")]
    [InlineData("enum class Hue { Red, Green }; using enum Hue;", "Red, Green", "Red, Blue, Green", "Green")]
    [InlineData("enum { Red, Green };", "Red, Green", "Blue, Red, Green", "Green Red")]
    [InlineData("enum Hue { Red, Dark, Green };", "Red, Dark, Green", "Red, Green", "Green")]
    [InlineData("enum Hue { Red, Dark = 4, Green };", "Red, Dark = 4", "Blue, Red, Dark = 4", "Red")]
    [InlineData("const int Base = 2; enum Hue { Red = Base, Green };", "Base = 2", "Base = 5", "Green Red")]
    [InlineData("\n#define BASE 2\nenum Hue { Red = BASE, Green };", "BASE 2", "BASE 5", "Green Red")]
    [InlineData("enum Hue { Red, Green }; enum Tone { Low, High };", "Low, High", "Low, Mid, High", "")]
    [InlineData("enum Hue { Red, Green };", "Red, Green", "Red, Green, Blue", "")]
    public void AnEnumeratorOfNoValue_IsCountedFromThoseBeforeIt(string type, string was, string now, string chosen)
        => Assert.Equal(chosen, string.Join(' ', ChosenBy(
            [("hue.hpp", "#pragma once\n" + type + "\n"), ("tests/hue_test.cpp", "#include <gtest/gtest.h>\n#include \"../hue.hpp\"\nTEST(Is, Green) { EXPECT_EQ(1, (int)Green); }\nTEST(Is, Red) { EXPECT_EQ(0, (int)Red); }\nTEST(Other, Is) { EXPECT_EQ(1, 1); }\n")],
            was, now)).Replace("Is.", string.Empty, StringComparison.Ordinal));

    /// <summary>The tests a change of <paramref name="was"/> to <paramref name="now"/> in the first of <paramref name="files"/> chooses, by their names.</summary>
    private static IReadOnlyList<string> ChosenBy((string Path, string Text)[] files, string was, string now, List<string>? ways = null)
    {
        Assert.Contains(was, files[0].Text, StringComparison.Ordinal);
        var before = AffectedTree.Of(files);
        files[0].Text = files[0].Text.Replace(was, now, StringComparison.Ordinal);
        var tree = before.With(files);
        var affected = tree.AffectedSince(before, [.. tree.ChangesSince(before)]);
        ways?.AddRange(affected.Tests.Select(test => string.Join("; ", AffectedTree.Said(affected.PathOf(test)))));
        return [.. affected.Tests.Select(test => tree.Queries.PartsOf(test.Id)[0].Node.Name).Order(StringComparer.Ordinal)];
    }
}
