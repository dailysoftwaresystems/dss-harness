using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What C's and C++'s implementations say for a change to be followed to the tests it affects: the paths their code makes,
/// the tests a framework's macros declare and what a runner lists each by, what runs around one, what a program begins at
/// and what runs as it starts, and where the code is not read.
/// </summary>
public sealed class CFamilyAffectedTests
{
    /// <summary>GoogleTest's macros that declare a test, and those that declare none, in a namespace.</summary>
    private const string GoogleTests = """
        #include <gtest/gtest.h>
        namespace shop {
        TEST(Cart, IsEmpty) { EXPECT_EQ(0, size()); }
        TEST_F(CartTest, DISABLED_Adds) { add(1); }
        GTEST_TEST(Cart, Holds) { return; }
        GTEST_TEST_F(CartTest, Removes) NO_SANITIZE("undefined") { remove(1); }
        TEST_P(PriceTest, IsPositive) { check(GetParam()); }
        TYPED_TEST(ListTest, Grows) { TypeParam value; grow(value); }
        TYPED_TEST_P(SetTest, Shrinks) {}
        class Cart { FRIEND_TEST(Cart, Holds); int size(); };
        }
        GTEST_ALLOW_UNINSTANTIATED_PARAMETERIZED_TEST(PriceTest);
        """;

    /// <summary>What GoogleTest's macros make the tests of a suite cases with, one given no name of its own.</summary>
    private const string GoogleCases = """
        #include <gtest/gtest.h>
        INSTANTIATE_TEST_SUITE_P(Low, PriceTest, testing::Values(lowest(), 2), name_of);
        INSTANTIATE_TEST_CASE_P(, PriceTest, testing::Range(0, 3));
        TYPED_TEST_SUITE(ListTest, ::testing::Types<Array, Chain>);
        TYPED_TEST_SUITE_P(SetTest);
        REGISTER_TYPED_TEST_SUITE_P(SetTest, Shrinks);
        INSTANTIATE_TYPED_TEST_SUITE_P(Mine, SetTest, Kinds);
        """;

    /// <summary>Catch2's macros, of both its versions.</summary>
    private const string Catch2Tests = """
        #include <catch2/catch_test_macros.hpp>
        TEST_CASE("adds one", "[math][fast]") { SECTION("by one") { add(1); } }
        TEST_CASE("adds " "two") { add(2); }
        TEST_CASE() { add(3); }
        SCENARIO("a cart empties", "[cart]") { GIVEN("a cart") { clear(); } }
        TEST_CASE_METHOD(Cart, "holds", "[.][cart]") { hold(); }
        SCENARIO_METHOD(Cart, "sells") { sell(); }
        TEST_CASE_PERSISTENT_FIXTURE(Cart, "keeps") { keep(); }
        TEMPLATE_TEST_CASE("sizes", "[list]", int, Item) { TestType value; grow(value); }
        TEMPLATE_PRODUCT_TEST_CASE("fills", "", Stack, Item) {}
        TEMPLATE_LIST_TEST_CASE_METHOD(Cart, "lists", "[list]", Kinds) {}
        TEMPLATE_TEST_CASE_SIG("counts", "[n]", ((int N), N), 1, Most) { count(N); }
        ANON_TEST_CASE() { add(4); }
        METHOD_AS_TEST_CASE(Cart::check, "checks", "[cart]")
        REGISTER_TEST_CASE(adds, "adds by itself");
        CATCH_TEST_CASE(NAME, "[math]") { add(5); }
        """;

    /// <summary>doctest's macros: in suites held, begun and said by a decorator, and templates.</summary>
    private const string DoctestTests = """
        #include "doctest.h"
        TEST_SUITE("math") {
        TEST_CASE("adds" * doctest::timeout(limit())) { add(1); }
        TEST_CASE_FIXTURE(Cart, "holds" * doctest::test_suite("cart")) { hold(); }
        TEST_SUITE("deep") { SCENARIO("a cart empties") { SUBCASE("once") { clear(); } } }
        TEST_CASE_CLASS("in a class") { add(2); }
        }
        TEST_CASE_TEMPLATE("sizes", T, int, Item) { T value; grow(value); }
        TEST_CASE_TEMPLATE_DEFINE("shapes", T, shapes_of) { T value; draw(value); }
        TEST_CASE_TEMPLATE_INVOKE(shapes_of, Circle, Square);
        TEST_CASE_TEMPLATE_APPLY(shapes_of, std::tuple<Oval>);
        TEST_SUITE_BEGIN("last" * doctest::skip());
        SCENARIO_TEMPLATE("kinds", U, Kinds) { U value; }
        TEST_SUITE_END();
        DOCTEST_TEST_CASE("prefixed" * doctest::test_suite(NAMED)) { add(3); }
        """;

    /// <summary>Boost.Test's macros that declare tests by themselves: in suites nested, with fixtures, decorators, types and datasets.</summary>
    private const string BoostTests = """
        #define BOOST_TEST_MODULE shop
        #include <boost/test/unit_test.hpp>
        BOOST_AUTO_TEST_SUITE(shop, * utf::label("slow"))
        BOOST_AUTO_TEST_CASE(adds) { add(1); }
        BOOST_FIXTURE_TEST_SUITE(cart, Cart)
        BOOST_TEST_DECORATOR(* utf::depends_on(first()))
        BOOST_AUTO_TEST_CASE(holds) { hold(); }
        BOOST_FIXTURE_TEST_CASE(sells, Shop, * utf::disabled()) { sell(); }
        BOOST_AUTO_TEST_SUITE_END()
        BOOST_AUTO_TEST_CASE_TEMPLATE(sizes, T, Kinds) { T value; grow(value); }
        BOOST_DATA_TEST_CASE(prices, data::xrange(3) ^ amounts(), index, amount) { check(index, amount); }
        BOOST_DATA_TEST_CASE_F(Cart, totals, data::make(all())) { check(sample, 1); }
        BOOST_AUTO_TEST_SUITE_END()
        BOOST_FIXTURE_TEST_CASE_TEMPLATE(fills, T, Kinds, Cart) {}
        BOOST_TEST_GLOBAL_FIXTURE(Database);
        BOOST_DATA_TEST_CASE(limits, bounds[0]) { check(sample, 2); }
        """;

    /// <summary>Boost.Test's tests that code makes of functions.</summary>
    private const string BoostRegistered = """
        #include <boost/test/unit_test.hpp>
        void adds();
        struct Shop { void sell(); };
        void suites() {
            boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE(&adds));
            suite->add(BOOST_CLASS_TEST_CASE(&Shop::sell, made));
            suite->add(BOOST_PARAM_TEST_CASE(&adds, prices(), last));
            suite->add(BOOST_TEST_CASE([] { add(1); }));
            suite->add(BOOST_TEST_CASE_NAME(&adds, "adds two"));
        }
        """;

    /// <summary>Boost.Test's tests that code makes of a function template its macro defines, one for each type of a list.</summary>
    private const string BoostTemplates = """
        #include <boost/test/unit_test.hpp>
        BOOST_TEST_CASE_TEMPLATE_FUNCTION(grows, T)
        {
            T value;
            grow(value);
        }
        using Kinds = boost::mpl::list<int, Item>;
        void suites() {
            suite->add(BOOST_TEST_CASE_TEMPLATE(grows, Kinds));
        }
        """;

    /// <summary>Catch2's texts over two lines.</summary>
    private const string Catch2Lines = "#include <catch2/catch_all.hpp>\nTEST_CASE(R\"(adds\none)\", R\"([fa\nst][slow])\") {}\n";

    /// <summary>doctest's: a suite's held, and one's a decorator says.</summary>
    private const string DoctestLines = "#include <doctest.h>\nTEST_SUITE(R\"(ma\nth)\") { TEST_CASE(\"a\") {} }\nTEST_CASE(\"b\" * doctest::test_suite(R\"(last\none)\")) {}\n";

    /// <summary>An enumeration whose values run over several lines, one of which registers a test.</summary>
    private const string Enumerators = """
        enum Kind {
            First =
                one(1,
                    2),
            Second, Third = BOOST_TEST_CASE(
                &adds)
        };
        """;

    /// <summary>Declarations of every form of declarator, and of initializer.</summary>
    private const string Declarators = """
        struct Holder {
            Holder() : made(new Widget) {}
            Widget *made, value, &other, *const last = nullptr;
            struct Part { static int count; std::function<void()> run; } part, *parts;
            enum { One } kind;
            enum Kind { Two } second;
            std::map<std::string, std::vector<Widget>> rows = { { "a", {} } };
            std::function<int(int)> run = [size = count()](int by) -> int { return size * by; };
            int (*(*maker)(int))(int) = table[0](1);
            int Holder::*member = &Holder::size;
        } holder, *holders[2] = { new Holder(), nullptr };
        """;

    // ---- The paths the code makes ----

    /// <summary>
    /// A path is what C++'s code joins - by <c>/</c> and <c>+</c>, a separator's character and the library's own among the
    /// operands, from the file itself and the folders above it, and through what the filesystem library, Boost's and
    /// the system's calls give, and a path's members - and each text of it is part of it and no name of its own.
    /// </summary>
    [Fact]
    public void ACppPath_IsWhatTheCodeJoins_AndItsTextsAreNoNamesOfTheirOwn()
    {
        var extract = Read("src/app/loader.cpp", """
            #include <filesystem>
            namespace fs = std::filesystem;
            void joined() {
                auto a = std::filesystem::path("a") / "a.json";
                auto b = fs::path(__FILE__).parent_path() / "b" / "b.json";
                auto c = fs::weakly_canonical(fs::path(__FILE__).parent_path()).parent_path() / "c/c.json";
                auto d = std::string("d") + '/' + "d.json";
                auto e = std::ifstream(("e" + std::string("/e.json")).c_str());
                auto f = boost::filesystem::absolute("f").string() + "/f.json";
                auto g = std::string("g") + fs::path::preferred_separator + "g.json";
                auto h = new fs::path("h");
                auto i = fs::canonical(fs::u8path("i")).lexically_normal() / "i.json";
                auto j = fs::path(__FILE__).remove_filename() / "j.json";
                auto k = std::string(dirname(__FILE__)) + "/k.json";
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 4), Path("b/b.json", 5, beside: true), Path("../c/c.json", 6, beside: true), Path("d/d.json", 7), Path("e/e.json", 8), Path("f/f.json", 9),
                Path("g/g.json", 10), Path("h", 11), Path("i/i.json", 12), Path("j.json", 13, beside: true), Path("k.json", 14, beside: true),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("a", true), ("a.json", true), ("b", true), ("b.json", true), ("c/c.json", true), ("d", true), ("d.json", true), ("e", true), ("/e.json", true), ("f", true),
                ("/f.json", true), ("g", true), ("g.json", true), ("h", true), ("i", true), ("i.json", true), ("j.json", true), ("/k.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false) => new(names, line) { Node = "cpp:joined()", Beside = beside };
    }

    /// <summary>
    /// A value the reader does not see is any folder before the first name - what <c>/=</c> appends to among them - any
    /// names between two, and the rest of a name or every file after the last; a path none of whose names is seen is none.
    /// </summary>
    [Fact]
    public void AValueNotSeen_BeforeBetweenAndAfterACppPathsNames_IsAnyOfThem()
    {
        var extract = Read("src/loader.cpp", """
            void computed() {
                auto a = root / "a" / "a.json";
                auto b = std::string("b/") + name + "/b.json";
                auto c = "c/" + name + ".json";
                auto d = fs::path(__FILE__).parent_path() / (name + "_d.json");
                auto e = fs::path("e") / name;
                auto f = name + "-" + name;
                path /= "g/g.json";
                auto h = fs::path(flag ? "h/one" : "h/two") / "h.json";
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 2), Path("b", 3, within: "**/b.json"), Path("c", 4, within: "**/*.json"), Path(".", 5, beside: true, within: "**/*_d.json"),
                Path("e", 6, within: "**"), Path("g/g.json", 8), Path("h.json", 9),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("a", true), ("a.json", true), ("b/", true), ("/b.json", true), ("c/", true), (".json", true), ("_d.json", true), ("e", true), ("-", false),
                ("g/g.json", true), ("h/one", false), ("h/two", false), ("h.json", true),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false, string? within = null) => new(names, line) { Node = "cpp:computed()", Beside = beside, Within = within };
    }

    /// <summary>
    /// One text is a path where a type of the filesystem library is made of it - by its own name, or one the file gives it
    /// or the library - in a call, in braces, or as the value of a variable or a parameter; a folder, where the type lists
    /// one.
    /// </summary>
    [Fact]
    public void OneText_IsThePathATypeOfTheLibraryIsMadeOf()
    {
        var extract = Read("src/loader.cpp", """
            #include <filesystem>
            namespace files = std::filesystem;
            using std::filesystem::path;
            using Path = files::path;
            typedef files::directory_iterator Entries;
            void declared(const path& f = "f") {
                path a = "a";
                const Path& b{"b"};
                files::path c("c");
                open(files::path{"d"});
                auto e = Path("e");
                Entries g("g/g");
                files::recursive_directory_iterator h{"h"};
            }
            """);

        Assert.Equal(
            [
                Path("f", 6), Path("a", 7), Path("b", 8), Path("c", 9), Path("d", 10), Path("e", 11), Path("g/g", 12, "**"), Path("h", 13, "**"),
            ],
            extract.Paths);
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));

        static ExtractPath Path(string names, int line, string? within = null) => new(names, line) { Node = "cpp:declared(const path&)", Within = within };
    }

    /// <summary>
    /// A name is the filesystem library's by the namespace before it - <c>fs</c> where the file does not say that is
    /// another's - or where the file takes it, and no other's is; and a text's own type makes no path by itself.
    /// </summary>
    /// <param name="head">What the file declares.</param>
    /// <param name="made">What its code makes.</param>
    /// <param name="names">The names of the path that is; <see langword="null"/> where it is none.</param>
    [Theory]
    [InlineData("using namespace std::filesystem;", "canonical(\"a\")", "a")]
    [InlineData("", "canonical(\"a\")", null)]
    [InlineData("", "path(\"a\")", null)]
    [InlineData("", "fs::path(\"a\")", "a")]
    [InlineData("namespace fs = app::files;", "fs::path(\"a\")", null)]
    [InlineData("namespace fs { struct path {}; }", "fs::path(\"a\")", null)]
    [InlineData("", "fs::copy(\"a\")", null)]
    [InlineData("", "std::ifstream(\"a\")", null)]
    [InlineData("", "std::string(\"a\")", null)]
    [InlineData("", "std::string(\"a\").c_str()", null)]
    [InlineData("", "std::string(std::string(\"a\"))", null)]
    [InlineData("", "fs::path(std::string(\"a\"))", "a")]
    public void AName_IsTheLibrarysWhereTheFileSaysSo(string head, string made, string? names)
    {
        var extract = Read("src/loader.cpp", $"{head}\nvoid f() {{ use({made}); }}\n");

        Assert.Equal(names, extract.Paths is { } paths ? Assert.Single(paths).Names : null);
        Assert.Equal([("a", names is not null)], Joined(extract));
    }

    /// <summary>
    /// A folder C++'s code lists - by the library's iterators, or the system's calls - is everything in it, below what the
    /// code computes of its name too; and a pattern it looks for is what it matches, the macro that makes a text wide read past.
    /// </summary>
    [Fact]
    public void AFolderListed_AndAPatternLookedFor_AreWhatTheyHoldAndMatch()
    {
        var extract = Read("src/loader.cpp", """
            void listed() {
                for (auto& a : fs::directory_iterator("a")) {}
                auto b = fs::recursive_directory_iterator(fs::path(__FILE__).parent_path() / "b");
                auto c = opendir("c");
                glob("d/*.json", 0, nullptr, &found);
                auto e = FindFirstFile(TEXT("e\\*.txt"), &data);
                ftw((std::string("f/") + name).c_str(), visit, 8);
                for (auto& g : fs::directory_iterator(fs::path(__FILE__).parent_path())) {}
                auto h = ::std::filesystem::directory_iterator(::std::filesystem::path("h") / name);
            }
            """);

        Assert.Equal(
            [
                Path("a", 2, "**"), Path("b", 3, "**", beside: true), Path("c", 4, "**"), Path("d", 5, "*.json"), Path("e", 6, "*.txt"), Path("f", 7, "**"),
                Path(".", 8, "**", beside: true), Path("h", 9, "**"),
            ],
            extract.Paths);
        Assert.All(Joined(extract), literal => Assert.True(literal.Joined, literal.Value));

        static ExtractPath Path(string names, int line, string within, bool beside = false) => new(names, line) { Node = "cpp:listed()", Beside = beside, Within = within };
    }

    /// <summary>A text is joined by its value, however it is written - wide, raw, with a suffix - and side by side in a macro's text, an initializer and a constructor's as anywhere.</summary>
    [Fact]
    public void ATextInAnyForm_AndWhereverItIsWritten_IsJoinedByItsValue()
    {
        var extract = Read("src/load.cpp", """
            #define CONFIG DATA_DIR "/config.json"
            static const char* names[] = { "a/" "a.json", "b" };
            struct Loader {
                Loader() : _file("c/" "c.json") {}
                const char* _data = ROOT "/d.json";
                const char* _file;
            };
            void texts() {
                auto e = L"e" L"/e.json";
                auto f = R"(f\)" "f.json";
                auto g = "g/"s + "g.json"s;
                auto h = u8R"x(h/)x"_text + "h.json";
            }
            extern "C" FOO_API void linked();
            """);

        Assert.Equal(
            [
                Path("config.json", 1, "cpp:src/load.cpp:CONFIG"), Path("a/a.json", 2, "cpp:src/load.cpp:names"), Path("d.json", 5, "cpp:Loader._data"),
                Path("c/c.json", 4, "cpp:Loader.Loader()"), Path("e/e.json", 9, "cpp:texts()"), Path("f/f.json", 10, "cpp:texts()"), Path("g/g.json", 11, "cpp:texts()"),
                Path("h/h.json", 12, "cpp:texts()"),
            ],
            extract.Paths);
        Assert.Equal(["b"], Joined(extract).Where(literal => !literal.Joined).Select(literal => literal.Value));
        Assert.DoesNotContain(Joined(extract), literal => literal.Value == "C");

        static ExtractPath Path(string names, int line, string node) => new(names, line) { Node = node };
    }

    /// <summary>
    /// In C texts side by side are a path, with a macro's name beside one a value not seen and <c>__FILE__</c> the file
    /// itself, and so are what the system's calls keep, list and look for; but no operator joins any, and a word of the
    /// language is no macro's name.
    /// </summary>
    [Fact]
    public void ACPath_IsTextsSideBySide_AndWhatTheSystemsCallsMakeOfOne()
    {
        var extract = Read("src/c/load.c", """
            const char *computed(void) {
                const char *a = DATA_DIR "/a/a.json";
                const char *b = "b/" NAME "/b.json";
                const char *c = "c/" NAME ".json";
                const char *d = "d" "/d.json";
                const char *e = __FILE__ "/../e.json";
                int f = open(realpath("f/" "f.json", buffer), 0);
                DIR *g = opendir("g");
                glob("h/*.json", 0, 0, &found);
                printf("%" PRIu64 "!", size);
                puts("j/" + 1);
                return "k/k.json";
            }
            """);

        Assert.Equal(
            [
                Path("a/a.json", 2), Path("b", 3, within: "**/b.json"), Path("c", 4, within: "**/*.json"), Path("d/d.json", 5), Path("e.json", 6, beside: true),
                Path("f/f.json", 7), Path("g", 8, within: "**"), Path("h", 9, within: "*.json"),
            ],
            extract.Paths);
        Assert.Equal(
            [
                ("/a/a.json", true), ("b/", true), ("/b.json", true), ("c/", true), (".json", true), ("d", true), ("/d.json", true), ("/../e.json", true), ("f/", true),
                ("f.json", true), ("g", true), ("h/*.json", true), ("%", false), ("!", false), ("j/", false), ("k/k.json", false),
            ],
            Joined(extract));

        static ExtractPath Path(string names, int line, bool beside = false, string? within = null) => new(names, line) { Node = "c:computed", Beside = beside, Within = within };
    }

    /// <summary>What an <c>#embed</c> takes in is an import, as what an <c>#include</c> does.</summary>
    [Fact]
    public void AnEmbed_IsAnImportOfWhatItTakesIn()
        => Assert.Equal(
            [
                new ExtractImport(CodeImportForms.Relative, "img/logo.png", 2),
                new ExtractImport(CodeImportForms.Ending, "img/logo.png", 2) { Fallback = true },
                new ExtractImport(CodeImportForms.Ending, "data/table.bin", 3),
            ],
            Read("src/logo.c", "static const unsigned char logo[] = {\n#embed \"img/logo.png\" limit(64)\n#embed <data/table.bin>\n};\n").Imports);

    // ---- The tests a framework's macros declare ----

    /// <summary>
    /// A GoogleTest test is listed by its suite and its own name, a disabled one's as it is written, with several cases
    /// where its suite has parameters or types; and no macro of GoogleTest's stands in the place of a declaration.
    /// </summary>
    [Fact]
    public void AGoogleTestMacro_DeclaresATest_ItsSuiteItsGroup()
    {
        var extract = Read("tests/cart_test.cc", GoogleTests);

        Assert.Equal(
            [
                Row("Cart", "IsEmpty"), Row("CartTest", "DISABLED_Adds"), Row("Cart", "Holds"), Row("CartTest", "Removes"),
                Row("PriceTest", "IsPositive", cases: true), Row("ListTest", "Grows", cases: true), Row("SetTest", "Shrinks", cases: true),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal([(3, CFamilyReading.UnexpandedMacro, false)], extract.Dynamic.Select(mark => (mark.Line, mark.Kind, mark.Unread)));

        static RunnerTestRow Row(string suite, string name, bool cases = false)
            => new($"cpp:tests/cart_test.cc:shop.{suite}.{name}", CodeTestFrameworks.GoogleTest, name, suite, Cases: cases);
    }

    /// <summary>
    /// A test's name or its suite's that is a macro the file defines is none a runner is said to list it by - GoogleTest's
    /// and Boost's macros expand it before they name anything, <c>MAYBE_Adds</c> standing for <c>DISABLED_Adds</c> - while
    /// its node is named as the code writes it.
    /// </summary>
    [Fact]
    public void ANameThatIsAMacro_IsNoneARunnerIsSaidToListItBy()
    {
        const string Defines = "#define MAYBE_Adds DISABLED_Adds\n#define MAYBE_Cart Cart\n";

        Assert.Equal(
            [
                new RunnerTestRow("cpp:tests/cart_test.cc:Cart.MAYBE_Adds", CodeTestFrameworks.GoogleTest, null, "Cart"),
                new RunnerTestRow("cpp:tests/cart_test.cc:MAYBE_Cart.Holds", CodeTestFrameworks.GoogleTest, "Holds", "?"),
                new RunnerTestRow("cpp:tests/cart_test.cc:Cart.Holds", CodeTestFrameworks.GoogleTest, "Holds", "Cart"),
            ],
            RunnerTestRow.Of(Read("tests/cart_test.cc", $"#include <gtest/gtest.h>\n{Defines}TEST(Cart, MAYBE_Adds) {{}}\nTEST(MAYBE_Cart, Holds) {{}}\nTEST(Cart, Holds) {{}}\n")));
        Assert.Equal(
            [
                new RunnerTestRow("cpp:tests/shop_test.cpp:MAYBE_Cart/MAYBE_Adds", CodeTestFrameworks.Boost, null, "?"),
                new RunnerTestRow("cpp:tests/shop_test.cpp:MAYBE_Cart/holds", CodeTestFrameworks.Boost, "holds", "?"),
            ],
            RunnerTestRow.Of(Read("tests/shop_test.cpp", $"#include <boost/test/unit_test.hpp>\n{Defines}BOOST_AUTO_TEST_SUITE(MAYBE_Cart)\nBOOST_AUTO_TEST_CASE(MAYBE_Adds) {{}}\nBOOST_AUTO_TEST_CASE(holds) {{}}\nBOOST_AUTO_TEST_SUITE_END()\n")));
    }

    /// <summary>
    /// A test is a member of its file alone, from its macro to the end of its body, named by its suite and its own name, as
    /// nothing in code is, and seen by nothing.
    /// </summary>
    [Fact]
    public void ATest_RunsFromItsMacroToItsBodysEnd_AndNothingSeesIt()
    {
        var extract = Read("tests/cart_test.cc", """
            #include <gtest/gtest.h>
            namespace shop {
            // An empty cart holds nothing.
            TEST(Cart,
                 IsEmpty)
            {
                size();
            }
            }
            """);
        var test = Assert.Single(extract.Nodes, node => node.Test);

        Assert.Equal(("cpp:tests/cart_test.cc:shop.Cart.IsEmpty", CodeNodeKinds.Member, "test", "Cart.IsEmpty"), (test.Id.Whole(), test.Kind, test.SubKind, test.Name));
        Assert.Equal((4, 8, (int?)6, "TEST(Cart, IsEmpty)"), (test.Start, test.End, test.BodyStart, test.Signature));
        Assert.Equal(("cpp:shop", "shop", "(tests)", "An empty cart holds nothing."), (test.Parent?.Whole(), test.Scope?.Whole(), test.SeenIn?.Whole(), test.Summary));
        Assert.Equal(["calls size 7 (0)"], Made(extract, test.Id.Whole()));
    }

    /// <summary>
    /// A test built on a fixture is in the fixture's scope, as its methods are, and makes it - what an alias of its name
    /// stands for too - and in its body <c>TestFixture</c> is the fixture; what GoogleTest runs around its tests, its
    /// constructors, its destructor and the fields code makes run with it, and a method of one of those names that takes
    /// arguments, a field no code makes and a static one do not.
    /// </summary>
    [Fact]
    public void ATestWithAFixture_IsInTheFixturesScope_AndMakesIt()
    {
        var extract = Read("tests/cart_test.cc", """
            #include <gtest/gtest.h>
            namespace shop {
            class CartTest : public ::testing::Test {
            protected:
                CartTest();
                void SetUp() override { fill(); }
                void SetUp(int count);
                static void SetUpTestSuite();
                void add(int count);
                int total; Cart cart; int made = make(); int set = 1; static Cart shared; inline static Cart kept = make();
            };
            using Basket = CartTest;
            void CartTest::TearDown() {}
            CartTest::~CartTest() {}
            void SetUp();
            TEST_F(Basket, Adds) {
                add(total);
                TestFixture::add(2);
                this->add(3);
            }
            }
            """);
        var test = Assert.Single(extract.Nodes, node => node.Test);

        Assert.Equal(("cpp:tests/cart_test.cc:shop.Basket.Adds", "shop.CartTest", "cpp:shop"), (test.Id.Whole(), test.Scope?.Whole(), test.Parent?.Whole()));
        Assert.Equal(
            [
                "instantiates Basket 16", "instantiates CartTest 16", "calls add 17 (1)", "uses total 17", "calls add 18 (1) type CartTest", "calls add 19 (1) this",
            ],
            Made(extract, test.Id.Whole()));
        Assert.Equal(
            [
                "cpp:shop.CartTest.CartTest()", "cpp:shop.CartTest.SetUp()", "cpp:shop.CartTest.SetUpTestSuite()", "cpp:shop.CartTest.cart", "cpp:shop.CartTest.made",
                "cpp:shop.CartTest.TearDown()", "cpp:shop.CartTest.~CartTest()",
            ],
            Ids(extract, node => node.WithHolder));
    }

    /// <summary>
    /// A fixture another file declares is in the scope it is named in there, which the test's file says is one, so what
    /// the fixture does not hold is looked for around it; one the code names by its scopes - in parentheses, as Catch2
    /// takes one - is in those, and a template's arguments are types its test names.
    /// </summary>
    [Fact]
    public void AFixtureOfAnotherFile_IsTheOneItsNameSays()
    {
        var extract = Read("tests/stock_test.cc", """
            #include <catch2/catch_all.hpp>
            namespace shop {
            TEST_F(StockTest, Fills) { fill(); }
            TEST_CASE_METHOD((stock::Shelf<Item, 2>), "holds") { hold(); }
            }
            """);

        Assert.Equal([("shop", true, null), ("shop.StockTest", true, "shop")], extract.Scopes.Select(scope => (scope.Name.Whole(), scope.Open, scope.Parent?.Whole())));
        Assert.Equal(["shop.StockTest", "shop.stock.Shelf"], extract.Nodes.Where(node => node.Test).Select(node => node.Scope!.Whole()));
        Assert.Equal(["instantiates StockTest 3", "calls fill 3 (0)"], Made(extract, "cpp:tests/stock_test.cc:shop.StockTest.Fills"));
        Assert.Equal(
            ["instantiates Shelf 4 type stock", "references Shelf 4 type stock", "references Item 4", "calls hold 4 (0)"],
            Made(extract, "cpp:tests/stock_test.cc:shop.\"holds\""));
    }

    /// <summary>
    /// What a suite's tests are made cases with is a node by the suite's name, which each of them uses by that name
    /// wherever it is written: a generator, what names its cases, the types it is given - and one with no name of its own
    /// is one too. The tests a suite's types are registered with are no code.
    /// </summary>
    [Fact]
    public void WhatASuiteIsInstantiatedWith_IsItsTests_ByItsName()
    {
        var extract = Read("tests/cases.cc", GoogleCases);

        Assert.Equal(
            [
                ("cpp:tests/cases.cc:Low/PriceTest.*", "PriceTest.*"), ("cpp:tests/cases.cc:PriceTest.*", "PriceTest.*"), ("cpp:tests/cases.cc:ListTest.*", "ListTest.*"),
                ("cpp:tests/cases.cc:SetTest.*", "SetTest.*"), ("cpp:tests/cases.cc:Mine/SetTest.*", "SetTest.*"),
            ],
            extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Fixture).Select(node => (node.Id.Whole(), node.Name)));
        Assert.Equal(5, extract.Nodes.Count);
        Assert.Equal(["calls Values 2 (2) type testing", "calls lowest 2 (0)", "uses name_of 2"], Made(extract, "cpp:tests/cases.cc:Low/PriceTest.*"));
        Assert.Equal(["calls Range 3 (2) type testing"], Made(extract, "cpp:tests/cases.cc:PriceTest.*"));
        Assert.Equal(["references Types 4 type testing", "references Array 4", "references Chain 4"], Made(extract, "cpp:tests/cases.cc:ListTest.*"));
        Assert.Empty(Made(extract, "cpp:tests/cases.cc:SetTest.*"));
        Assert.Equal(["uses Kinds 7"], Made(extract, "cpp:tests/cases.cc:Mine/SetTest.*"));
        Assert.Empty(extract.Dynamic);

        var tests = Read("tests/cart_test.cc", GoogleTests);

        Assert.Equal(
            ["instantiates PriceTest 7", "uses PriceTest.* 7 fixture cpp ?", "calls check 7 (1)", "calls GetParam 7 (0)"],
            Made(tests, "cpp:tests/cart_test.cc:shop.PriceTest.IsPositive"));
        Assert.Equal(
            ["instantiates ListTest 8", "uses ListTest.* 8 fixture cpp ?", "calls grow 8 (1)"],
            Made(tests, "cpp:tests/cart_test.cc:shop.ListTest.Grows"));

        var linked = Link(("tests/cart_test.cc", GoogleTests), ("tests/cases.cc", GoogleCases));

        Assert.Equal(
            [
                "cpp:tests/cart_test.cc:shop.ListTest.Grows cpp:tests/cases.cc:ListTest.*",
                "cpp:tests/cart_test.cc:shop.PriceTest.IsPositive cpp:tests/cases.cc:Low/PriceTest.*",
                "cpp:tests/cart_test.cc:shop.PriceTest.IsPositive cpp:tests/cases.cc:PriceTest.*",
                "cpp:tests/cart_test.cc:shop.SetTest.Shrinks cpp:tests/cases.cc:Mine/SetTest.*",
                "cpp:tests/cart_test.cc:shop.SetTest.Shrinks cpp:tests/cases.cc:SetTest.*",
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses).Select(edge => $"{edge.From} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A Catch2 test is listed by its text, texts side by side one, a scenario's as Catch2 begins it, and by its tags - by
    /// no name where it is given none or a macro makes it - and with several cases where it is made for types; a section
    /// is part of its test.
    /// </summary>
    [Fact]
    public void ACatch2Macro_DeclaresATest_ByItsTextAndItsTags()
    {
        var extract = Read("tests/math_test.cpp", Catch2Tests);

        Assert.Equal(
            [
                Row("\"adds one\"", "adds one", "math,fast"), Row("\"adds \" \"two\"", "adds two"), Row("TEST_CASE()", null), Row("\"a cart empties\"", "Scenario: a cart empties", "cart"),
                Row("\"holds\"", "holds", ".,cart"), Row("\"sells\"", "Scenario: sells"), Row("\"keeps\"", "keeps"), Row("\"sizes\"", "sizes", "list", cases: true),
                Row("\"fills\"", "fills", cases: true), Row("\"lists\"", "lists", "list", cases: true), Row("\"counts\"", "counts", "n", cases: true),
                Row("ANON_TEST_CASE()", null), Row("\"checks\"", "checks", "cart"), Row("\"adds by itself\"", "adds by itself"), Row("NAME", null, "math"),
            ],
            RunnerTestRow.Of(extract));
        Assert.DoesNotContain(extract.Dynamic, mark => mark.Unread);

        static RunnerTestRow Row(string id, string? name, string? tags = null, bool cases = false)
            => new($"cpp:tests/math_test.cpp:{id}", CodeTestFrameworks.Catch2, name, Cases: cases, Tags: tags);
    }

    /// <summary>
    /// A Catch2 test makes its fixture, uses what its types and values are, and reads its body with the names its macro
    /// declares as none of the code's; one made of a function calls it, and makes the type it is a method of.
    /// </summary>
    [Fact]
    public void ACatch2Test_ReachesWhatItsMacroIsGiven()
    {
        var extract = Read("tests/math_test.cpp", Catch2Tests);

        Assert.Equal(["instantiates Cart 6", "calls hold 6 (0)"], Made(extract, "cpp:tests/math_test.cpp:\"holds\""));
        Assert.Equal(["uses Item 9", "calls grow 9 (1)"], Made(extract, "cpp:tests/math_test.cpp:\"sizes\""));
        Assert.Equal(["uses Stack 10", "uses Item 10"], Made(extract, "cpp:tests/math_test.cpp:\"fills\""));
        Assert.Equal(["uses Most 12", "calls count 12 (1)"], Made(extract, "cpp:tests/math_test.cpp:\"counts\""));
        Assert.Equal(["calls check 14 named Cart", "instantiates Cart 14 ?"], Made(extract, "cpp:tests/math_test.cpp:\"checks\""));
        Assert.Equal(["calls adds 15"], Made(extract, "cpp:tests/math_test.cpp:\"adds by itself\""));
    }

    /// <summary>
    /// A doctest test is listed by its text without its decorators, in the innermost suite around it alone - held in
    /// braces, or begun and ended - or in the one a decorator says, by no name where code makes that one's.
    /// </summary>
    [Fact]
    public void ADoctestMacro_DeclaresATest_InItsInnermostSuite()
    {
        var extract = Read("tests/math_test.cpp", DoctestTests);

        Assert.Equal(
            [
                Row("\"math\"/\"adds\"", "adds", "math"), Row("\"math\"/\"holds\"", "holds", "cart"), Row("\"deep\"/\"a cart empties\"", "  Scenario: a cart empties", "deep"),
                Row("\"math\"/\"in a class\"", "in a class", "math"), Row("\"sizes\"", "sizes", cases: true), Row("\"shapes\"", "shapes", cases: true),
                Row("\"last\"/\"kinds\"", "  Scenario: kinds", "last", cases: true), Row("\"prefixed\"", "prefixed", "?"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(
            [
                ("cpp:tests/math_test.cpp:\"math\"", "TEST_SUITE(\"math\")", 2, 2, false), ("cpp:tests/math_test.cpp:\"deep\"", "TEST_SUITE(\"deep\")", 5, 5, false),
                ("cpp:tests/math_test.cpp:\"last\"", "TEST_SUITE_BEGIN(\"last\")", 12, 12, false),
            ],
            extract.Nodes.Where(node => node.SubKind == "testSuite").Select(node => (node.Id.Whole(), node.Name, node.Start, node.End, node.Test)));
        Assert.DoesNotContain(extract.Dynamic, mark => mark.Unread);

        static RunnerTestRow Row(string id, string name, string? suite = null, bool cases = false)
            => new($"cpp:tests/math_test.cpp:{id}", CodeTestFrameworks.Doctest, name, suite, Cases: cases);
    }

    /// <summary>
    /// A scenario's name is what its own framework's runner prints, doctest's after two spaces more than Catch2's: none
    /// where the file does not say which it is. Any other test's, a template's among them, is its text alone.
    /// </summary>
    /// <param name="text">The file.</param>
    /// <param name="name">The name of its one test.</param>
    [Theory]
    [InlineData("SCENARIO(\"a\") {}", null)]
    [InlineData("#include \"catch2/catch_all.hpp\"\n#include \"doctest.h\"\nSCENARIO(\"a\") {}", null)]
    [InlineData("SCENARIO(\"a\", \"[b]\") {}", "Scenario: a")]
    [InlineData("SCENARIO_METHOD(Cart, \"a\") {}", "Scenario: a")]
    [InlineData("CATCH_SCENARIO(\"a\") {}", "Scenario: a")]
    [InlineData("SCENARIO(\"a\" * skip()) {}", "  Scenario: a")]
    [InlineData("SCENARIO_CLASS(\"a\") {}", "  Scenario: a")]
    [InlineData("SCENARIO_TEMPLATE_DEFINE(\"a\", T, kinds) {}", "  Scenario: a")]
    [InlineData("DOCTEST_SCENARIO(\"a\") {}", "  Scenario: a")]
    [InlineData("TEST_CASE(\"a\") {}", "a")]
    [InlineData("TEST_CASE_TEMPLATE(\"a\", T, int) {}", "a")]
    [InlineData("TEMPLATE_TEST_CASE(\"a\", \"\", int) {}", "a")]
    public void AScenariosName_IsTheOneItsRunnerPrints(string text, string? name)
        => Assert.Equal(name, Assert.Single(RunnerTestRow.Of(Read("tests/a.cpp", text))).Name);

    /// <summary>The suite a doctest decorator says is its text, texts side by side one; none where code makes it, or it is empty.</summary>
    /// <param name="given">What the decorator is given.</param>
    /// <param name="suite">The suite: a <c>?</c> for none.</param>
    [Theory]
    [InlineData("\"math\"", "math")]
    [InlineData("\"ma\" \"th\"", "math")]
    [InlineData("\"\"", "?")]
    [InlineData("NAMED", "?")]
    [InlineData("\"math\" + kind", "?")]
    public void ASuiteADecoratorSays_IsItsText(string given, string suite)
        => Assert.Equal(suite, Assert.Single(RunnerTestRow.Of(Read("tests/a.cpp", $"#include <doctest.h>\nTEST_CASE(\"a\" * doctest::test_suite({given})) {{}}\n"))).Groups);

    /// <summary>A name, a tag and a suite that a raw string writes over two lines are alike whatever the file's line endings are.</summary>
    /// <param name="ending">How the file ends a line.</param>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ATextOverTwoLines_IsAlikeWhateverEndsThem(string ending)
    {
        var test = Assert.Single(RunnerTestRow.Of(Read("tests/a.cpp", Catch2Lines.Replace("\n", ending, StringComparison.Ordinal))));

        Assert.Equal(("adds\none", "fa\nst,slow"), (test.Name, test.Tags));
        Assert.Equal(
            [("a", "ma\nth"), ("b", "last\none")],
            RunnerTestRow.Of(Read("tests/b.cpp", DoctestLines.Replace("\n", ending, StringComparison.Ordinal))).Select(row => (row.Name, row.Groups)));
    }

    /// <summary>A name and a suite an escape cuts a character of are whole text, the part of it a replacement character.</summary>
    [Fact]
    public void ATextWithHalfACharacter_IsKeptWhole()
    {
        // Half of a pair, as C++ escapes it: written apart, so that it is C++'s escape and not C#'s.
        const string Half = "\"\\" + "ud800\"";
        var fixture = new CodeGraphFixture("tests/a.cpp", $"#include <doctest.h>\nTEST_CASE({Half} * doctest::test_suite({Half})) {{}}\n");
        var test = Assert.Single(RunnerTestRow.Of(Read(fixture.Path, fixture.Text)));
        var replaced = ((char)0xFFFD).ToString();

        Assert.Equal((replaced, replaced), (test.Name, test.Groups));
        CodeGraphContract.Sound(new CppExtractor(), [fixture]);
    }

    /// <summary>A doctest test uses its suite, whose decorators are the suite's code, and its own are its; and one defined by a template uses what it is invoked and applied with, by the name they share.</summary>
    [Fact]
    public void ADoctestTest_ReachesItsSuite_ItsDecorators_AndWhatItIsInvokedWith()
    {
        var extract = Read("tests/math_test.cpp", DoctestTests);

        Assert.Equal(
            ["uses TEST_SUITE(\"math\") 3 own cpp:tests/math_test.cpp:\"math\"", "calls timeout 3 (1) type doctest", "calls limit 3 (0)", "calls add 3 (1)"],
            Made(extract, "cpp:tests/math_test.cpp:\"math\"/\"adds\""));
        Assert.Equal(
            ["instantiates Cart 4", "uses TEST_SUITE(\"math\") 4 own cpp:tests/math_test.cpp:\"math\"", "calls test_suite 4 (1) type doctest", "calls hold 4 (0)"],
            Made(extract, "cpp:tests/math_test.cpp:\"math\"/\"holds\""));
        Assert.Equal(["uses Item 8", "calls grow 8 (1)"], Made(extract, "cpp:tests/math_test.cpp:\"sizes\""));
        Assert.Equal(["uses shapes_of.* 9 fixture cpp ?", "calls draw 9 (1)"], Made(extract, "cpp:tests/math_test.cpp:\"shapes\""));
        Assert.Equal(["uses Circle 10", "uses Square 10"], Made(extract, "cpp:tests/math_test.cpp:shapes_of.*"));
        Assert.Equal(["references Oval 11"], Made(extract, "cpp:tests/math_test.cpp:shapes_of.*~2"));
        Assert.Equal(["calls skip 12 (0) type doctest"], Made(extract, "cpp:tests/math_test.cpp:\"last\""));
    }

    /// <summary>
    /// A Boost test is listed by its name in every suite around it, outermost first, with several cases where it is made
    /// for types or a dataset; what the program is run with is no test, and its project's.
    /// </summary>
    [Fact]
    public void ABoostMacro_DeclaresATest_InEverySuiteAroundIt()
    {
        var extract = Read("tests/shop_test.cpp", BoostTests);

        Assert.Equal(
            [
                Row("shop/adds", "adds", "shop"), Row("shop/cart/holds", "holds", "shop > cart"), Row("shop/cart/sells", "sells", "shop > cart"),
                Row("shop/sizes", "sizes", "shop", cases: true), Row("shop/prices", "prices", "shop", cases: true), Row("shop/totals", "totals", "shop", cases: true),
                Row("fills", "fills", cases: true), Row("limits", "limits", cases: true),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["cpp:tests/shop_test.cpp:BOOST_TEST_GLOBAL_FIXTURE(Database)"], Ids(extract, node => node.WithProject));
        Assert.Empty(extract.Dynamic);

        var decorated = Assert.Single(extract.Nodes, node => node.Name == "holds");
        Assert.Equal((6, 7, "BOOST_TEST_DECORATOR(* utf::depends_on(first())) BOOST_AUTO_TEST_CASE(holds)"), (decorated.Start, decorated.End, decorated.Signature));

        static RunnerTestRow Row(string id, string name, string? suites = null, bool cases = false)
            => new($"cpp:tests/shop_test.cpp:{id}", CodeTestFrameworks.Boost, name, suites, Cases: cases);
    }

    /// <summary>
    /// A Boost test makes its fixture - its own, else its suite's - and calls the set-up and the tear-down Boost calls of
    /// one that has them; it uses its suite, which uses the one around it; and its decorators, its types and its dataset
    /// are its code, the dataset's values named by its macro, or <c>sample</c>.
    /// </summary>
    [Fact]
    public void ABoostTest_ReachesItsFixture_ItsSuites_AndWhatItsMacroIsGiven()
    {
        var extract = Read("tests/shop_test.cpp", BoostTests);

        Assert.Equal(["calls label 3 (1) type utf"], Of("shop"));
        Assert.Equal(["uses BOOST_AUTO_TEST_SUITE(shop) 4 own cpp:tests/shop_test.cpp:shop", "calls add 4 (1)"], Of("shop/adds"));
        Assert.Equal([.. Fixture("Cart", 5), "uses BOOST_AUTO_TEST_SUITE(shop) 5 own cpp:tests/shop_test.cpp:shop"], Of("shop/cart"));
        Assert.Equal(
            [.. Fixture("Cart", 7), "uses BOOST_FIXTURE_TEST_SUITE(cart) 7 own cpp:tests/shop_test.cpp:shop/cart", "calls depends_on 6 (1) type utf", "calls first 6 (0)", "calls hold 7 (0)"],
            Of("shop/cart/holds"));
        Assert.Equal(
            [.. Fixture("Shop", 8), "uses BOOST_FIXTURE_TEST_SUITE(cart) 8 own cpp:tests/shop_test.cpp:shop/cart", "calls disabled 8 (0) type utf", "calls sell 8 (0)"],
            Of("shop/cart/sells"));
        Assert.Equal(["uses BOOST_AUTO_TEST_SUITE(shop) 10 own cpp:tests/shop_test.cpp:shop", "uses Kinds 10", "calls grow 10 (1)"], Of("shop/sizes"));
        Assert.Equal(
            ["uses BOOST_AUTO_TEST_SUITE(shop) 11 own cpp:tests/shop_test.cpp:shop", "calls xrange 11 (1) type data", "calls amounts 11 (0)", "calls check 11 (2)"],
            Of("shop/prices"));
        Assert.Equal(
            [.. Fixture("Cart", 12), "uses BOOST_AUTO_TEST_SUITE(shop) 12 own cpp:tests/shop_test.cpp:shop", "calls make 12 (1) type data", "calls all 12 (0)", "calls check 12 (2)"],
            Of("shop/totals"));
        Assert.Equal([.. Fixture("Cart", 14), "uses Kinds 14"], Of("fills"));
        Assert.Equal(Fixture("Database", 15), Of("BOOST_TEST_GLOBAL_FIXTURE(Database)"));
        Assert.Equal(["uses bounds 16", "calls check 16 (2)"], Of("limits"));

        IEnumerable<string> Of(string name) => Made(extract, $"cpp:tests/shop_test.cpp:{name}");

        static string[] Fixture(string name, int line) => [$"instantiates {name} {line}", $"calls setup {line} (0) type {name} ?", $"calls teardown {line} (0) type {name} ?"];
    }

    /// <summary>
    /// A test code makes of a function is one of its own inside that code, listed by the function's name or the text its
    /// macro is given: it calls the function, makes the type it is a method of, and uses the code around it where no
    /// function is named, or more than one and a text is given - an instance, values. Only code says which suite it is
    /// in, but for the program's own.
    /// </summary>
    [Fact]
    public void ATestCodeRegisters_CallsItsFunction()
    {
        var extract = Read("tests/shop_test.cpp", BoostRegistered);

        Assert.Equal(
            [
                Row("adds", "adds"), Row("BOOST_CLASS_TEST_CASE", null, "?"), Row("adds~2", "adds", "?", cases: true), Row("BOOST_TEST_CASE", null, "?"),
                Row("\"adds two\"", "adds two", "?"),
            ],
            RunnerTestRow.Of(extract));
        Assert.All(extract.Nodes.Where(node => node.Test), node => Assert.Equal(("cpp:suites()", "(tests)"), (node.Parent?.Whole(), node.SeenIn?.Whole())));
        Assert.Equal(["calls adds 5"], Of("adds"));
        Assert.Equal(["calls sell 6 named Shop", "instantiates Shop 6 ?", "uses suites 6 own cpp:suites()"], Of("BOOST_CLASS_TEST_CASE"));
        Assert.Equal(["calls adds 7", "uses suites 7 own cpp:suites()"], Of("adds~2"));
        Assert.Equal(["uses suites 8 own cpp:suites()"], Of("BOOST_TEST_CASE"));
        Assert.Equal(["calls adds 9"], Of("\"adds two\""));

        // What its macro is given is the code around it's.
        Assert.Equal(
            [("uses", "adds", 5), ("uses", "sell", 6), ("uses", "made", 6), ("uses", "adds", 7), ("calls", "prices", 7), ("uses", "last", 7), ("uses", "adds", 9)],
            extract.References.Where(reference => reference.From == "cpp:suites()" && reference.Name is "adds" or "sell" or "made" or "prices" or "last")
                .Select(reference => (reference.Kind, reference.Name, reference.Line)));
        Assert.Empty(extract.Dynamic);

        IEnumerable<string> Of(string name) => Made(extract, $"cpp:tests/shop_test.cpp:suites/{name}");

        static RunnerTestRow Row(string id, string? name, string? suites = null, bool cases = false)
            => new($"cpp:tests/shop_test.cpp:suites/{id}", CodeTestFrameworks.Boost, name, suites, Cases: cases);
    }

    /// <summary>
    /// A test made of a function template for each type of a list is one with several cases: it calls the template, which
    /// its own macro defines as a function and no test, its type a name of no type the code declares; and it uses the
    /// code around it, which uses the list.
    /// </summary>
    [Fact]
    public void ATestMadeOfATemplate_CallsIt_AndUsesWhatUsesItsTypes()
    {
        var extract = Read("tests/list_test.cpp", BoostTemplates);

        Assert.Equal(
            [new RunnerTestRow("cpp:tests/list_test.cpp:suites/grows", CodeTestFrameworks.Boost, "grows", "?", Cases: true)],
            RunnerTestRow.Of(extract));

        var template = Assert.Single(extract.Nodes, node => node.Id == "cpp:tests/list_test.cpp:grows");

        Assert.Equal(("function", "grows", false, 2, 6, (int?)3), (template.SubKind, template.Name, template.Test, template.Start, template.End, template.BodyStart));
        Assert.Equal("BOOST_TEST_CASE_TEMPLATE_FUNCTION(grows, T)", template.Signature);
        Assert.Null(template.SeenIn);
        Assert.Equal(["calls grow 5 (1)"], Made(extract, "cpp:tests/list_test.cpp:grows"));
        Assert.Equal(["calls grows 9", "uses suites 9 own cpp:suites()"], Made(extract, "cpp:tests/list_test.cpp:suites/grows"));
        Assert.Contains("uses Kinds 9", Made(extract, "cpp:suites()"));
        Assert.DoesNotContain(extract.Dynamic, mark => mark.Unread);
        Assert.Contains(
            Link(("tests/list_test.cpp", BoostTemplates)).Edges,
            edge => edge is { From: "cpp:tests/list_test.cpp:suites/grows", Kind: CodeEdgeKinds.Calls, To: "cpp:tests/list_test.cpp:grows" });
    }

    /// <summary>
    /// A chain of two scopes or more reaches the repository's declaration through each scope it writes as a link: a
    /// templated scope between two <c>::</c> is a use of its type, as an untemplated one is, and the call after it the
    /// type's member; a type a brace initializes behind two scopes is made; and a chain written from inside a namespace is
    /// looked for from there - each edge as sure as a chain of one scope is. A name before <c>::</c> is a type's or a scope's,
    /// never a value's, as C++ looks it up: a field of that name, nearer than the scope, is passed over.
    /// </summary>
    [Fact]
    public void AChainOfScopes_ReachesTheRepositorysDeclarations_ThroughEachScope()
    {
        var linked = Link(
            ("include/app/util.hpp", """
                #pragma once
                namespace app::util {
                template <class T> struct Box { static int make(); };
                struct Point { int x, y; };
                struct Plain { static int make(); };
                }
                """),
            ("src/use.cpp", """
                #include "app/util.hpp"
                int made()
                {
                    return app::util::Box<int>::make() + app::util::Plain::make();
                }
                void point()
                {
                    take(app::util::Point{1, 2});
                }
                namespace app {
                int relative()
                {
                    return util::Box<int>::make();
                }
                struct Maker
                {
                    int util = 0;
                    int make()
                    {
                        take(util::Point{1, 2});
                        return util::Plain::make() + util;
                    }
                };
                }
                """));
        string[] declared = ["cpp:app.util.Box", "cpp:app.util.Box.make()", "cpp:app.util.Point", "cpp:app.util.Plain", "cpp:app.util.Plain.make()"];

        Assert.Equal(
            [
                "cpp:app.Maker.make() calls cpp:app.util.Plain.make() 21 exact",
                "cpp:app.Maker.make() instantiates cpp:app.util.Point 20 exact",
                "cpp:app.Maker.make() uses cpp:app.util.Plain 21 exact",
                "cpp:app.relative() calls cpp:app.util.Box.make() 13 exact",
                "cpp:app.relative() uses cpp:app.util.Box 13 exact",
                "cpp:made() calls cpp:app.util.Box.make() 4 exact",
                "cpp:made() calls cpp:app.util.Plain.make() 4 exact",
                "cpp:made() uses cpp:app.util.Box 4 exact",
                "cpp:made() uses cpp:app.util.Plain 4 exact",
                "cpp:point() instantiates cpp:app.util.Point 8 exact",
            ],
            linked.Edges.Where(edge => declared.Contains(edge.To) && edge.From.StartsWith("cpp:", StringComparison.Ordinal) && !edge.From.StartsWith("cpp:app.util", StringComparison.Ordinal))
                .Select(edge => $"{edge.From} {edge.Kind} {edge.To} {edge.Line} {edge.Confidence}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A macro of the file's own whose text writes a framework's test is a test itself, in a suite and by a name what it is
    /// given makes - none a text says - where the link finds no use of it; each use of it where a declaration stands, with a
    /// body or without, is a test by its macro, listed so (<see cref="ExtractNode.TestByMacro"/>), and so is a macro whose
    /// text writes one of those, and a use of it. One whose text writes none is no test, nor is a use of it. Linked with
    /// another file's such macro, a use of it tests what its body calls.
    /// </summary>
    [Fact]
    public void AMacroThatWritesATest_IsATestOfNamesCodeMakes()
    {
        var extract = Read("tests/stack_test.cpp", """
            #include <gtest/gtest.h>
            #define STACK_TESTS(Fixture) \
                TEST_F(Fixture, Pushes) { push(); } \
                TEST_F(Fixture, Pops) { pop(); }
            #define PLAIN(x) (x + 1)
            #define MORE_TESTS(Fixture) STACK_TESTS(Fixture)
            STACK_TESTS(VectorTest)
            PLAIN(seven);
            MORE_TESTS(ListTest)
            """);

        Assert.Equal(
            [
                new RunnerTestRow("cpp:tests/stack_test.cpp:STACK_TESTS", CodeTestFrameworks.GoogleTest, null, "?"),
                new RunnerTestRow("cpp:tests/stack_test.cpp:MORE_TESTS", CodeTestFrameworks.GoogleTest, null, "?"),
                new RunnerTestRow("cpp:tests/stack_test.cpp:STACK_TESTS(VectorTest)", "googletest,catch2,doctest,boost", null, "?"),
                new RunnerTestRow("cpp:tests/stack_test.cpp:MORE_TESTS(ListTest)", "googletest,catch2,doctest,boost", null, "?"),
            ],
            RunnerTestRow.Of(extract));
        Assert.Equal(["cpp:tests/stack_test.cpp:STACK_TESTS", "cpp:tests/stack_test.cpp:MORE_TESTS"], Ids(extract, node => node.Test));
        Assert.Equal(["cpp:tests/stack_test.cpp:STACK_TESTS(VectorTest)", "cpp:tests/stack_test.cpp:MORE_TESTS(ListTest)"], Ids(extract, node => node.TestByMacro));

        // Linked with the header that defines its macro, a use of it is a test of what its body calls; a use of a macro no
        // file defines tests nothing.
        var linked = Link(
            ("tests/cart_test.h", "#pragma once\n#include <gtest/gtest.h>\n#define CART_TEST(name) TEST(Cart, name)\n"),
            ("tests/cart.h", "void add();\n"),
            ("tests/cart_test.cpp", "#include \"cart_test.h\"\n#include \"cart.h\"\nCART_TEST(Adds)\n{\n    add();\n}\nBENCH_CASE(Speed)\n{\n    add();\n}\n"));
        var tests = linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Tests).ToList();

        Assert.Contains(tests, edge => edge is { From: "cpp:tests/cart_test.cpp:CART_TEST(Adds)", To: "cpp:add()" });
        Assert.DoesNotContain(tests, edge => edge.From.Contains("BENCH_CASE", StringComparison.Ordinal));
    }

    /// <summary>An enumerator ends where its value does, and so holds a test its value registers.</summary>
    [Fact]
    public void AnEnumerator_EndsWhereItsValueDoes()
    {
        var extract = Read("tests/kinds.cpp", Enumerators);

        Assert.Equal(
            [("cpp:First", 2, 4), ("cpp:Second", 5, 5), ("cpp:Third", 5, 6)],
            extract.Nodes.Where(node => node.SubKind == "enumerator").Select(node => (node.Id.Whole(), node.Start, node.End)));

        var test = Assert.Single(extract.Nodes, node => node.Test);

        Assert.Equal(("cpp:Third", 5, 6), (test.Parent?.Whole(), test.Start, test.End));
    }

    /// <summary>
    /// Linked with its fixture's file, a test reaches its fixture, what that is built on, its suite and what its body
    /// names of either, as a method does; and a call by a test's name reaches no test.
    /// </summary>
    [Fact]
    public void ATest_IsLinkedAsAMethodOfItsFixture_AndByNoName()
    {
        var linked = Link(
            ("tests/database.hpp", """
                #pragma once
                struct Database { void setup(); void teardown(); void open(); };
                """),
            ("tests/shop_test.cpp", """
                #include <boost/test/unit_test.hpp>
                #include "database.hpp"
                struct Shop : Database { void sell(); };
                BOOST_FIXTURE_TEST_SUITE(shop, Shop)
                BOOST_AUTO_TEST_CASE(sells) { open(); sell(); }
                BOOST_AUTO_TEST_SUITE_END()
                void adds() { sells(); }
                void all() { boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE(&adds)); }
                """));

        Assert.Equal(
            [
                "cpp:tests/shop_test.cpp:all/adds calls cpp:adds()",
                "cpp:tests/shop_test.cpp:shop calls cpp:Database.setup()",
                "cpp:tests/shop_test.cpp:shop calls cpp:Database.teardown()",
                "cpp:tests/shop_test.cpp:shop instantiates cpp:Shop",
                "cpp:tests/shop_test.cpp:shop/sells calls cpp:Database.open()",
                "cpp:tests/shop_test.cpp:shop/sells calls cpp:Database.setup()",
                "cpp:tests/shop_test.cpp:shop/sells calls cpp:Database.teardown()",
                "cpp:tests/shop_test.cpp:shop/sells calls cpp:Shop.sell()",
                "cpp:tests/shop_test.cpp:shop/sells instantiates cpp:Shop",
                "cpp:tests/shop_test.cpp:shop/sells uses cpp:tests/shop_test.cpp:shop",
            ],
            linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates or CodeEdgeKinds.Uses && edge.From.StartsWith("cpp:tests/", StringComparison.Ordinal))
                .Select(edge => $"{edge.From} {edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
        Assert.DoesNotContain(linked.Edges, edge => edge is { From: "cpp:adds()", Kind: CodeEdgeKinds.Calls });
    }

    /// <summary>
    /// Whose a macro is that several frameworks have: the one's whose header the file includes, else whose own names it
    /// writes - but one it defines itself; else, of Catch2 and doctest, the one whose arguments it is given, else either's.
    /// A <c>TEST</c> nothing says is GoogleTest's is a test no framework is said of. A macro the file defines, or a common
    /// name given what no framework gives it, declares no test, and is one not read.
    /// </summary>
    /// <param name="text">The file.</param>
    /// <param name="frameworks">The frameworks of its tests; <see langword="null"/> where it declares none.</param>
    [Theory]
    [InlineData("TEST_CASE(\"a\") {}", "catch2,doctest")]
    [InlineData("SCENARIO(\"a\") {}", "catch2,doctest")]
    [InlineData("TEST_CASE(\"a\", \"[b]\") {}", "catch2")]
    [InlineData("TEST_CASE() {}", "catch2")]
    [InlineData("TEST_CASE(\"a\" * skip()) {}", "doctest")]
    [InlineData("TEST_CASE(\"a\") { REQUIRE_THAT(1, one()); }", "catch2")]
    [InlineData("TEST_CASE(\"a\") { SUBCASE(\"b\") {} }", "doctest")]
    [InlineData("#define SUBCASE(x) if (x)\nTEST_CASE(\"a\") { SUBCASE(\"b\") {} }", "catch2,doctest")]
    [InlineData("TEST_CASE(\"a\") {}\nTEST_CASE_FIXTURE(Cart, \"b\") {}", "doctest")]
    [InlineData("#include \"catch.hpp\"\nTEST_CASE(\"a\") { SUBCASE(\"b\") {} }", "catch2")]
    [InlineData("#include <doctest/doctest.h>\nTEST_CASE(NAME) {}", "doctest")]
    [InlineData("#include \"catch2/catch_all.hpp\"\n#include \"doctest.h\"\nTEST_CASE(\"a\") {}", "catch2,doctest")]
    [InlineData("#include \"gmock/gmock.h\"\nTEST(a, b) {}", "googletest")]
    [InlineData("TEST(a, b) { EXPECT_TRUE(one()); }", "googletest")]
    [InlineData("TEST(a, b) {}", "")]
    [InlineData("TEST(a) {}", null)]
    [InlineData("TEST(a, \"b\") {}", null)]
    [InlineData("TEST(a, b);", null)]
    [InlineData("#define TEST(a, b) void a##b()\nTEST(a, b) {}", null)]
    [InlineData("TEST_CASE(a) {}", null)]
    [InlineData("REGISTER_LISTENER(\"a\", 1, Listener);", null)]
    public void AMacrosFramework_IsWhatTheFileShows(string text, string? frameworks)
    {
        var extract = Read("tests/a.cpp", text);

        Assert.Equal(frameworks, extract.Nodes.Any(node => node.Test) ? string.Join(';', RunnerTestRow.Of(extract).Select(row => row.Frameworks).Distinct(StringComparer.Ordinal)) : null);
        Assert.Equal(frameworks is null, extract.Dynamic.Any(mark => mark.Unread));
    }

    /// <summary>C's own test frameworks have no macro the reader knows, so a C file declares no test.</summary>
    [Fact]
    public void ACFile_DeclaresNoTest()
        => Assert.DoesNotContain(Read("tests/a.c", "#include \"gtest/gtest.h\"\nTEST(a, b) {}\n").Nodes, node => node.Test);

    // ---- What runs with a project, and what a program begins at ----

    /// <summary>
    /// What GoogleTest's environment sets up and tears down is run for its whole project, where the file shows the type is
    /// one, and so is a function an attribute says is run as the program is loaded or unloaded - said by its prototype too.
    /// </summary>
    [Fact]
    public void WhatRunsForTheWholeProgram_SaysSo()
    {
        var extract = Read("tests/run.cpp", """
            #include <gtest/gtest.h>
            using testing::Environment;
            class Database : public Environment {
                Database();
                void SetUp() override {}
            };
            class Pool : public Database { void TearDown() override {} };
            class Server : public ::testing::Environment { void SetUp() override {} void stop() {} };
            class CartTest : public testing::Test { void SetUp() override {} };
            void Database::TearDown() {}
            __attribute__((constructor)) static void load() {}
            void unload() __attribute__((destructor));
            void unload() {}
            [[gnu::constructor]] void begin() {}
            [[nodiscard]] int end() { return 0; }
            """);

        Assert.Equal(
            [
                "cpp:Database.SetUp()", "cpp:Pool.TearDown()", "cpp:Server.SetUp()", "cpp:Database.TearDown()", "cpp:tests/run.cpp:load()", "cpp:unload()~2", "cpp:unload()", "cpp:begin()",
            ],
            Ids(extract, node => node.WithProject));
        Assert.Equal(["cpp:Database.Database()", "cpp:CartTest.SetUp()"], Ids(extract, node => node.WithHolder));
    }

    /// <summary>
    /// What C++ runs by no name the code writes is run with what holds it, so a change to it reaches the code that uses
    /// its type or loads its file: an operator - a member's, a conversion, a call's, a free one - and the begin and end a
    /// range-for calls, a type's of none and a free one of the value it is given; not a free function of those names given
    /// none, nor another member.
    /// </summary>
    [Fact]
    public void WhatTheLanguageRunsByNoName_IsRunWithWhatHoldsIt()
    {
        var extract = Read("src/money.h", """
            struct Money {
                int cents;
                Money operator+(Money other) const { return {cents + other.cents}; }
                explicit operator bool() const { return cents != 0; }
                int operator()(int scale) const { return cents * scale; }
                int *begin() { return &cents; }
                int *end() { return &cents + 1; }
                void add(int more) { cents += more; }
            };
            bool operator==(Money left, Money right);
            int *begin(Money &money);
            int *end(Money &money);
            int begin();
            """);

        Assert.Equal(
            [
                "cpp:Money.operator+(Money)const", "cpp:Money.operator bool()const", "cpp:Money.operator()(int)const", "cpp:Money.begin()", "cpp:Money.end()",
                "cpp:operator==(Money,Money)", "cpp:begin(Money&)", "cpp:end(Money&)",
            ],
            Ids(extract, node => node.WithHolder));
    }

    /// <summary>
    /// A variable that is its file's alone, that code makes as the program starts and that nothing else in the file names
    /// is run for its project, as one that registers a function is; not one the compiler makes, one the file names, one
    /// another file may, a type's, nor a header's.
    /// </summary>
    [Fact]
    public void AVariableThereForWhatMakingItDoes_IsRunWithItsProject()
    {
        const string Text = """
            static Registrar shapes("shapes", &make_shape);
            static Registrar circles(&make_circle);
            static const int total = count_all();
            namespace { Registrar hidden = make_hidden(); }
            static int plain = 3;
            constexpr static Table table(1);
            static Registrar used("used");
            int run() { return used.size(); }
            Registrar shared("shared");
            struct Holder { static Registrar one; };
            Registrar Holder::one("one");
            """;
        var extract = Read("src/shapes.cpp", Text);

        Assert.Equal(["cpp:src/shapes.cpp:shapes", "cpp:src/shapes.cpp:circles", "cpp:src/shapes.cpp:total", "cpp:src/shapes.cpp:hidden"], Ids(extract, node => node.WithProject));
        Assert.Equal(["uses make_circle 2"], Made(extract, "cpp:src/shapes.cpp:circles").Where(made => made.StartsWith("uses", StringComparison.Ordinal)));
        Assert.Empty(Ids(Read("src/shapes.hpp", Text), node => node.WithProject));
    }

    /// <summary>
    /// What making a value of a type makes of a field of it, and a program's start of a file's own variable: a value of its
    /// type, where that is a type whose making runs code, and it is no pointer, no reference and no function pointer; a
    /// value the standard library's type holds, from its making or where it is given one; and what its initializer calls
    /// or makes. A cast, bounds and a function pointer's parameters make nothing, nor does a lambda that is not called.
    /// </summary>
    /// <param name="declared">How the field, or the variable after its <c>static</c>, is declared.</param>
    /// <param name="made">Whether it is made so.</param>
    [Theory]
    [InlineData("Widget w;", true)]
    [InlineData("const Widget w;", true)]
    [InlineData("Widget w{1};", true)]
    [InlineData("Widget w = other;", true)]
    [InlineData("Widget w[2];", true)]
    [InlineData("Box<std::unique_ptr<Widget>> w;", true)]
    [InlineData("int w = 1 + (2);", false)]
    [InlineData("Kind w = Kind::One;", false)]
    [InlineData("enum Other w = First;", false)]
    [InlineData("Widget* w;", false)]
    [InlineData("Widget *const w = nullptr;", false)]
    [InlineData("Widget* w = &other;", false)]
    [InlineData("Widget* w = (Widget*)raw;", false)]
    [InlineData("Widget* w = (Widget*)(raw);", false)]
    [InlineData("Widget* w = static_cast<Widget*>(raw);", false)]
    [InlineData("Widget* w[count()];", false)]
    [InlineData("Widget* w = new Widget();", true)]
    [InlineData("Widget* w = new Widget;", true)]
    [InlineData("Widget* w{new Widget};", true)]
    [InlineData("Widget* w = find();", true)]
    [InlineData("Widget* w[2] = { nullptr, find() };", true)]
    [InlineData("int Widget::*w = &Widget::size;", false)]
    [InlineData("Widget& w = other;", false)]
    [InlineData("Widget&& w = other;", false)]
    [InlineData("const Widget& w = Widget{1};", true)]
    [InlineData("const Widget& w = Box<Widget>{1};", true)]
    [InlineData("Widget (&w)[2] = rows;", false)]
    [InlineData("Shape (*w)(Canvas&);", false)]
    [InlineData("Shape (*w)(Canvas& canvas) = &make;", false)]
    [InlineData("Shape (*w)(Canvas&) = pick();", true)]
    [InlineData("Shape (*w[2])(Canvas&) = { &make, &make };", false)]
    [InlineData("std::unique_ptr<Widget> w;", false)]
    [InlineData("std::unique_ptr<Widget> w = nullptr;", false)]
    [InlineData("std::unique_ptr<Widget> w = std::make_unique<Widget>();", true)]
    [InlineData("std::shared_ptr<Widget> w{other};", false)]
    [InlineData("std::shared_ptr<Widget> w{new Widget};", true)]
    [InlineData("std::optional<Widget> w;", false)]
    [InlineData("std::optional<Widget> w = std::nullopt;", false)]
    [InlineData("std::optional<Widget> w{std::nullopt};", false)]
    [InlineData("std::optional<Widget> w{3};", true)]
    [InlineData("std::vector<Widget> w;", false)]
    [InlineData("std::vector<Widget> w = {};", false)]
    [InlineData("std::vector<Widget> w[2];", false)]
    [InlineData("std::vector<Widget> w{1, 2};", true)]
    [InlineData("std::vector<Widget*> w{&other};", false)]
    [InlineData("std::vector<Widget *const> w{&other};", false)]
    [InlineData("std::vector<Widget (*)(int)> w{&make};", false)]
    [InlineData("std::vector<int> w{1, 2};", false)]
    [InlineData("std::vector<Kind> w{Kind::One};", false)]
    [InlineData("std::vector<std::pair<int, Widget>> w;", false)]
    [InlineData("std::vector w{1, other};", true)]
    [InlineData("std::map<std::string, Widget> w;", false)]
    [InlineData("std::map<std::string, std::vector<Widget>> w = { { \"a\", {} } };", true)]
    [InlineData("std::array<Widget, 2> w;", true)]
    [InlineData("std::array<Widget*, 2> w;", false)]
    [InlineData("std::array<int, Count> w;", false)]
    [InlineData("std::array<std::vector<Widget>, 2> w;", false)]
    [InlineData("std::pair<int, Widget> w;", true)]
    [InlineData("std::pair<int, Widget&> w{1, other};", false)]
    [InlineData("std::atomic<Widget> w;", true)]
    [InlineData("std::expected<Widget, Error> w;", true)]
    [InlineData("std::expected<int, Error> w;", false)]
    [InlineData("std::expected<int, Error> w = other;", true)]
    [InlineData("std::tuple<int, int, Widget> w;", true)]
    [InlineData("std::variant<Widget, int> w;", true)]
    [InlineData("std::variant<std::monostate, Widget> w;", false)]
    [InlineData("std::variant<std::monostate, Widget> w = 3;", true)]
    [InlineData("std::string w = \"a\";", false)]
    [InlineData("std::thread w;", false)]
    [InlineData("std::thread w{run};", true)]
    [InlineData("std::lock_guard<Shelf> w{shelf};", true)]
    [InlineData("std::function<Widget(int)> w;", false)]
    [InlineData("std::function<Widget(int)> w = [](int size) -> Widget { return make(size); };", false)]
    [InlineData("std::function<Widget(int)> w = [size = count()](int) { return make(size); };", true)]
    [InlineData("auto w = [](int size) -> const app::Widget* { return make(size); };", false)]
    [InlineData("auto w = []<class T>(T size) -> app::Box<T> { return make(size); };", false)]
    [InlineData("int w = [] { return count(); }();", true)]
    [InlineData("int w = table[0];", false)]
    [InlineData("int w = table[0] * Size{2};", true)]
    [InlineData("int w = table[0](1);", true)]
    [InlineData("int w = (*pick)(1);", true)]
    [InlineData("int w = sizeof(Widget);", false)]
    [InlineData("size_t w = size_t(1);", false)]
    [InlineData("struct { int x; } w = { .x{1} };", false)]
    [InlineData("struct { int x; } w = { .x{count()} };", true)]
    [InlineData("auto w = make();", true)]
    [InlineData("auto w = other;", false)]
    public void WhatMakesAValue_IsItsTypeOrItsInitializer(string declared, bool made)
        => AssertMade("enum class Kind { One };\n", declared, made);

    /// <summary>
    /// A type is the standard library's by the namespace before it, or where the file takes it from there - by its name,
    /// or with all of them where the file defines none of that name - and any other is one whose making runs code.
    /// </summary>
    /// <param name="head">What the file declares before.</param>
    /// <param name="declared">How the field, or the variable after its <c>static</c>, is declared.</param>
    /// <param name="made">Whether making a value makes it.</param>
    [Theory]
    [InlineData("", "::std::vector<int> w;", false)]
    [InlineData("", "core::vector<int> w;", true)]
    [InlineData("", "vector<int> w;", true)]
    [InlineData("using std::vector;\n", "vector<int> w;", false)]
    [InlineData("using std::string;\n", "string w;", false)]
    [InlineData("using namespace std;\n", "vector<int> w;", false)]
    [InlineData("using namespace std;\n", "unique_ptr<Widget> w;", false)]
    [InlineData("using namespace std;\n", "pair<int, Widget> w;", true)]
    [InlineData("using namespace std;\n", "Widget w;", true)]
    [InlineData("using namespace std;\nstruct vector {};\n", "vector w;", true)]
    [InlineData("using namespace app;\n", "vector<int> w;", true)]
    public void TheStandardLibrarysTypes_AreTheOnesTheFileSays(string head, string declared, bool made) => AssertMade(head, declared, made);

    /// <summary>
    /// Each declarator of a declaration is a value, a pointer or a reference by its own marks; what the body of a type
    /// holds says nothing of the variables after it, and neither an enumeration's nor those of a template's own parameter
    /// are made by code; and what a constructor gives a field is the constructor's own code.
    /// </summary>
    [Fact]
    public void EachDeclarator_IsMadeByItsOwnMarks_AndWhatAConstructorGivesIsItsCode()
    {
        var extract = Read("src/holder.cpp", """
            struct Holder {
                Holder() : made(new Widget) {}
                Widget *made, value, &other, *const last = nullptr;
                struct Part { static int count; std::function<void()> run; } part, *parts;
                enum { One } kind;
                enum Kind { Two } second;
                void use() { part(); }
            };
            template <class T> struct Box { T item; Holder held; };
            """);

        Assert.Equal(["cpp:Holder.Holder()", "cpp:Holder.value", "cpp:Holder.part", "cpp:Box.held"], Ids(extract, node => node.WithHolder));
        Assert.Equal(["instantiates Widget 2"], Made(extract, "cpp:Holder.Holder()"));
        Assert.Equal(["calls part 7 (0)"], Made(extract, "cpp:Holder.use()"));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>A variable only a macro's text names besides its declaration is named; one a macro's parameter is named as is not.</summary>
    [Fact]
    public void AVariableAMacrosTextNames_IsNamed()
        => Assert.Equal(
            ["cpp:src/r.cpp:writer"],
            Ids(
                Read("src/r.cpp", """
                    #define USE reader.go()
                    #define RUN(writer) writer.go()
                    static Registrar reader("reader");
                    static Registrar writer("writer");
                    """),
                node => node.WithProject));

    /// <summary>
    /// A class with a pure virtual member of its own is one no value is made of: one its own body says is virtual, or
    /// overrides another, its <c>= 0</c> under no condition - no member of a class it holds or is built on, no field a
    /// macro names, and no comparison with a 0.
    /// </summary>
    [Fact]
    public void AClassWithAPureMemberOfItsOwn_IsOneNoValueIsMadeOf()
    {
        var extract = Read("src/shapes.hpp", """
            class Shape { public: virtual double area() const = 0; };
            struct Round : Shape { double area() const override; };
            struct Base { virtual ~Base() = 0; };
            Base::~Base() {}
            template <class T> struct Visitor { virtual void visit(T& value) = 0; };
            struct Outer { struct Inner { virtual void run() = 0; }; };
            struct Late : Round { double area() const override = 0; };
            struct Checked { virtual void run() noexcept(Size == 0); void stop() requires Size == 0; };
            struct Some {
            #if DEBUG
                virtual void run() = 0;
            #endif
                virtual void stop()
            #if DEBUG
                    = 0
            #endif
                ;
            #if DEBUG
                virtual
            #endif
                void go() = 0;
            };
            struct Named { int FIELD(count) = 0; virtual void run(int size = 0); virtual void stop() = delete; };
            """);

        Assert.Equal(["cpp:Shape", "cpp:Base", "cpp:Visitor", "cpp:Outer.Inner", "cpp:Late"], Ids(extract, node => node.Unmade));
        Assert.Equal(
            [
                "cpp:Shape.area()const", "cpp:Base.~Base()~2", "cpp:Visitor.visit(T&)", "cpp:Outer.Inner.run()", "cpp:Late.area()const", "cpp:Some.run()", "cpp:Some.stop()",
                "cpp:Some.go()", "cpp:Named.FIELD(count)",
            ],
            Ids(extract, node => node.Modifiers.Contains("pure", StringComparer.Ordinal)));
    }

    /// <summary>A program begins at a main with a body at its file's scope, Windows' among them, in C as in C++; at none of a namespace's or a type's, nor a prototype.</summary>
    [Fact]
    public void AProgram_BeginsAtItsMain()
    {
        var extract = Read("src/main.cpp", """
            int main(int argc, char** argv) { return run(); }
            int wmain();
            namespace app { int main() { return 0; } }
            struct App { int main() { return 0; } };
            extern "C" { int wmain(int argc, wchar_t** argv) { return 0; } }
            int APIENTRY WinMain(HINSTANCE instance) { return 0; }
            int mains() { return 0; }
            """);

        Assert.Equal(["cpp:src/main.cpp:main(int,char**)", "cpp:src/main.cpp:wmain(int,wchar_t**)", "cpp:src/main.cpp:WinMain(HINSTANCE)"], Ids(extract, node => node.Entry));
        Assert.Equal(["c:src/main.c:main"], Ids(Read("src/main.c", "int main(void) { return 0; }\n"), node => node.Entry));
    }

    /// <summary>
    /// A program's own beginning that runs a test framework's tests is run with its project, as an environment is: one
    /// that calls what runs them - GoogleTest's, GoogleMock's, Boost.Test's - or makes the runner that does by its scope -
    /// doctest's context, Catch2's session; not one that runs none, nor a C program's, nor a function of another name.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="code">Its code.</param>
    /// <param name="runs">Whether its beginning runs a framework's tests.</param>
    [Theory]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) {\n    testing::InitGoogleTest(&argc, argv);\n    testing::UnitTest::GetInstance()->listeners().Append(new Printer);\n    return RUN_ALL_TESTS();\n}\n", true)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) { ::testing::InitGoogleMock(&argc, argv); return run(); }\n", true)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) {\n    doctest::Context context;\n    context.applyCommandLine(argc, argv);\n    return context.run();\n}\n", true)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) { return Catch::Session().run(argc, argv); }\n", true)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) { return boost::unit_test::unit_test_main(&init, argc, argv); }\n", true)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) { Context context; return context.run(); }\n", false)]
    [InlineData("tests/main.cpp", "int main(int argc, char** argv) { return run(argc); }\n", false)]
    [InlineData("tests/main.cpp", "int start(int argc, char** argv) { return RUN_ALL_TESTS(); }\n", false)]
    [InlineData("tests/main.c", "int main(int argc, char** argv) { return RUN_ALL_TESTS(); }\n", false)]
    public void AMainThatRunsATestFramework_IsRunWithItsProject(string path, string code, bool runs)
    {
        var extract = Read(path, code);
        var main = Assert.Single(extract.Nodes, node => node.Name is "main" or "start");

        Assert.Equal((main.Name == "main", runs), (main.Entry, main.WithProject));
    }

    // ---- What is not read, and what is a variable ----

    /// <summary>
    /// A mark says its code is not read where a bracket is left open, and where a macro stands in the place of a
    /// declaration or of a body's head; not where one is part of a declaration that is read, and never for a call.
    /// </summary>
    [Fact]
    public void AMark_SaysWhatIsNotRead()
    {
        var extract = Read("src/u.c", """
            #if 0
            this is not ( code
            #endif
            DECLARE_LIST(queue);
            G_BEGIN_DECLS
            static EXPORT(1) int count;
            int (*pick(void))(int) { return run(); }
            static void go(struct ops *o) { o->read(); MAX(1, 2); }
            IMPLEMENT_MODULE;
            """);

        Assert.Equal(
            [
                (2, CFamilyReading.OpenBranch, true), (4, CFamilyReading.UnexpandedMacro, true), (5, CFamilyReading.UnexpandedMacro, true), (6, CFamilyReading.UnexpandedMacro, false),
                (7, CFamilyReading.UnexpandedMacro, true), (8, CFamilyReading.PointerCall, false), (8, CFamilyReading.UnexpandedMacro, false),
                (9, CFamilyReading.UnexpandedMacro, true),
            ],
            extract.Dynamic.Select(mark => (mark.Line, mark.Kind, mark.Unread)));
    }

    /// <summary>A type named from the global scope is one a declaration names, whatever word stands before its <c>::</c>; a name that goes on others, after a template's parameter, is none.</summary>
    [Fact]
    public void ATypeNamedFromTheGlobalScope_IsReferenced()
    {
        var extract = Read("src/first.hpp", """
            const ::app::Shape& first(::Part part, const ::app::Box<Item>* box, typename Box<int>::type last);
            template <class T> void second(typename T::type value);
            """);

        Assert.Equal(["first", "second"], extract.Nodes.Select(node => node.Name));
        Assert.Equal(
            ["references Shape 1 type app", "references Part 1", "references Box 1 type app", "references Item 1", "references type 1 type Box"],
            Made(extract, extract.Nodes[0].Id.Whole()));
        Assert.Empty(Made(extract, extract.Nodes[1].Id.Whole()));
    }

    /// <summary>
    /// What C++ writes between a name's parentheses makes a variable where it begins as a value does, and no parameter: an
    /// operator, a lambda, a brace, a value's word, or a function or a variable the file declares. A type's name, one the
    /// file does not show, and an attribute begin a parameter; and a star or an ampersand with no name before its
    /// parentheses is a pointer's or a reference's declarator.
    /// </summary>
    [Fact]
    public void AValueBetweenANamesParentheses_MakesAVariable()
    {
        var extract = Read("src/v.cpp", """
            int make();
            struct Part {};
            Registrar a(make);
            Registrar b(&other);
            Registrar c([] { return 1; });
            Registrar d(-size);
            Registrar e(Part);
            Registrar f([[maybe_unused]] Part part);
            Registrar g({ 1, 2 });
            Registrar h(unknown);
            Registrar i(nullptr);
            Shape (*made)(int);
            int (&alias)[3] = numbers;
            """);

        Assert.Equal(
            [
                ("make", "function"), ("a", "variable"), ("b", "variable"), ("c", "variable"), ("d", "variable"), ("e", "function"), ("f", "function"), ("g", "variable"),
                ("h", "function"), ("i", "variable"), ("made", "variable"), ("alias", "variable"),
            ],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Name, node.SubKind)));
    }

    /// <summary>
    /// The first of several declarators is headed by the declaration up to its own end; each after it, and each after a
    /// type's body, by the type - none of its body - and what is its own. A function pointer's parameters are none of
    /// the code of it, wherever among them it stands.
    /// </summary>
    [Fact]
    public void EachDeclarator_IsHeadedByItsTypeAndWhatIsItsOwn()
    {
        var extract = Read("src/a.c", """
            static int first = 1, *second = &first, third[3];
            struct S { int z; } s, *ps;
            typedef unsigned char u8, *bytes;
            typedef struct Node { int v; } Node, *List;
            int (*reads)(int code), (*writes)(int limit) = on_write;
            int only = 1;
            struct F { int x; } const fixed;
            """);

        Assert.Equal(
            [
                ("first", "static int first = 1"), ("second", "static int *second = &first"), ("third", "static int third[3]"), ("s", "struct S s"), ("ps", "struct S *ps"),
                ("u8", "typedef unsigned char u8"), ("bytes", "typedef unsigned char *bytes"), ("List", "typedef struct Node *List"),
                ("reads", "int (*reads)(int code)"), ("writes", "int (*writes)(int limit) = on_write"), ("only", "int only = 1"),
                ("fixed", "struct F const fixed"),
            ],
            extract.Nodes.Where(node => node.SubKind is "variable" or "typedef").Select(node => (node.Name, node.Signature)));
        Assert.Equal(["uses on_write 5"], Made(extract, "c:writes"));
        Assert.Empty(Made(extract, "c:reads"));
        Assert.Empty(extract.Dynamic);

        // The type whose member a pointer is to is that pointer's own.
        Assert.Equal(["int Holder::*size", "int count"], Read("src/b.cpp", "int Holder::*size, count;\n").Nodes.Select(node => node.Signature));
    }

    /// <summary>The name of what is declared in parentheses is the one before its own bounds and parameters, whose names it is none of; its bounds are its code.</summary>
    [Fact]
    public void ANameInParentheses_IsTheOneBeforeItsBoundsAndItsParameters()
    {
        var extract = Read("src/a.c", """
            int (*table[SIZE])(int code);
            int (*pick(int which))(int code);
            int (*(*made)(int kind))(int code);
            """);

        Assert.Equal(["table", "pick", "made"], extract.Nodes.Select(node => node.Name));
        Assert.Equal([("c:table", "SIZE")], extract.References.Select(reference => (reference.From.Whole(), reference.Name)));
    }

    /// <summary>
    /// A static member is defined where it is given its value outside its type, in the type's scope, and its declaration
    /// in the type is its prototype; one given its value there, or that its type may be, is its own definition.
    /// </summary>
    [Fact]
    public void AStaticMember_IsDefinedOutsideItsType()
    {
        var extract = Read("src/counter.cpp", """
            struct Counter {
                static int total;
                static Table table;
                static inline Table ready;
                static constexpr int most = 3;
                int each;
            };
            int Counter::total = first();
            app::Table Counter::table("rows");
            """);

        Assert.Equal(
            [
                ("cpp:Counter.total~2", true, 2), ("cpp:Counter.table~2", true, 3), ("cpp:Counter.ready", false, 4), ("cpp:Counter.most", false, 5), ("cpp:Counter.each", false, 6),
                ("cpp:Counter.total", false, 8), ("cpp:Counter.table", false, 9),
            ],
            extract.Nodes.Where(node => node.SubKind == "field").Select(node => (node.Id.Whole(), node.Prototype, node.Start)));
        Assert.All(extract.Nodes.Where(node => node.SubKind == "field"), node => Assert.Equal("Counter", node.Scope?.Whole()));
        Assert.Equal(["calls first 8 (0)"], Made(extract, "cpp:Counter.total"));
    }

    // ---- Any text, however long and however deep ----

    /// <summary>
    /// What each framework's macros declare is a sound extract, the same every time - of every cut of their text too, each
    /// mark of a kind the help names.
    /// </summary>
    [Fact]
    public void EveryCutOfATestFile_GivesASoundExtract()
    {
        CodeGraphFixture[] files =
        [
            new("tests/cart_test.cc", GoogleTests), new("tests/cases.cc", GoogleCases), new("tests/math_test.cpp", Catch2Tests), new("tests/suite_test.cpp", DoctestTests),
            new("tests/shop_test.cpp", BoostTests), new("tests/all_test.cpp", BoostRegistered), new("tests/list_test.cpp", BoostTemplates), new("tests/lines_test.cpp", Catch2Lines),
            new("tests/suites_test.cpp", DoctestLines), new("tests/kinds.cpp", Enumerators), new("src/holder.cpp", Declarators),
        ];

        CodeGraphContract.Deterministic(new CppExtractor(), files);
        CodeGraphContract.Sound(new CppExtractor(), files);
        CodeGraphContract.Tolerant(new CppExtractor(), files);
    }

    /// <summary>
    /// Suites nested five thousand deep - held in one another's braces, and begun one after another - are read whole from a
    /// stack of a megabyte: a doctest test is in the innermost alone, a Boost test in each, and the test after the last is
    /// in none.
    /// </summary>
    [Fact]
    public async Task SuitesFiveThousandDeep_AreReadWhole()
        => Assert.Equal(
            new ChildRunAnswer(0, "5001 1 5002 5000 0", ""),
            await ChildRun.MethodAsync(typeof(CFamilyAffectedTests), nameof(FiveThousandSuites), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="SuitesFiveThousandDeep_AreReadWhole"/>: how many nodes each text has, and how many suites each test is in.</summary>
    internal static string FiveThousandSuites() => SmallStack.Run(() =>
    {
        var held = Read("a.cpp", "#include <doctest.h>\n" + string.Concat(Enumerable.Repeat("TEST_SUITE(\"s\") { ", 5_000)) + "TEST_CASE(\"a\") {}" + string.Concat(Enumerable.Repeat(" }", 5_000)) + "\n");
        var begun = Read("b.cpp", string.Concat(Enumerable.Repeat("BOOST_AUTO_TEST_SUITE(s)\n", 5_000)) + "BOOST_AUTO_TEST_CASE(a) {}\n" + string.Concat(Enumerable.Repeat("BOOST_AUTO_TEST_SUITE_END()\n", 5_000)) + "BOOST_AUTO_TEST_CASE(b) {}\n");
        var tests = held.Nodes.Concat(begun.Nodes).Where(node => node.Test).Select(node => node.Listed!.Groups?.Count ?? 0).ToList();

        return $"{held.Nodes.Count} {tests[0]} {begun.Nodes.Count} {tests[1]} {tests[2]}";
    });

    /// <summary>A macro with no body is no test, however many stand one after another: only the one a body follows is, each before it one not read.</summary>
    [Fact]
    public void TenThousandMacrosWithNoBody_AreNoTests()
    {
        var extract = Read("tests/a.cpp", string.Concat(Enumerable.Repeat("TEST(a, b)\n", 10_000)) + "TEST(a, c) { run(); }\n");

        Assert.Equal(["cpp:tests/a.cpp:a.c"], Ids(extract, node => node.Test));
        Assert.Equal(10_000, extract.Dynamic.Count(mark => mark.Unread));
    }

    /// <summary>
    /// The declarators of one declaration are read in work linear in how many they are - the tokens looked at, each
    /// declarator's header among them - each headed by its own.
    /// </summary>
    [Fact]
    public void ManyDeclarators_AreReadInLinearWork()
    {
        static string Names(int count) => string.Join(", ", Enumerable.Range(0, count).Select(at => $"v{at}"));

        LinearWork.Holds(count => () => Read("src/a.cpp", $"int {Names(count)};\n"), 500);
        LinearWork.Holds(count => () => Read("src/b.cpp", $"typedef int {Names(count)};\n"), 500);

        var names = Enumerable.Range(0, 3).Select(at => $"v{at}").ToList();
        Assert.Equal(names.Select(name => $"int {name}"), Read("src/a.cpp", $"int {Names(3)};\n").Nodes.Select(node => node.Signature));
        Assert.Equal(names.Select(name => $"typedef int {name}"), Read("src/b.cpp", $"typedef int {Names(3)};\n").Nodes.Select(node => node.Signature));
    }

    /// <summary>
    /// The declarations of a body that leaves out what ends each, each begun after an <c>else</c>, are each read up to
    /// the next, in work linear in how many they are - the tokens looked at - where reading each to the block's end would
    /// read the later declarators of all that follow it again; each later declarator is still its declaration's
    /// variable, no use.
    /// </summary>
    [Fact]
    public void DeclarationsOfABodyLeftOpen_AreEachReadUpToTheNext()
    {
        static string Text(int many) => "int f(void) { " + string.Concat(Enumerable.Range(0, many).Select(at => $"else int a{at} = 0, b{at} = 0 ")) + "}\n";

        LinearWork.Holds(many => () => Read("src/many.c", Text(many)), 200);
        Assert.DoesNotContain(Read("src/many.c", Text(200)).References, reference => reference.Kind == CodeEdgeKinds.Uses);
    }

    /// <summary>A test macro's name called deep in code is read in work linear in how deep: what each call holds is not looked through for the text a test is given.</summary>
    [Fact]
    public void TestMacrosCalledDeep_AreReadInLinearWork()
    {
        static string Text(int deep) => "void f() { " + string.Concat(Enumerable.Repeat("TEST_CASE(", deep)) + "x" + new string(')', deep) + "; }\n";

        LinearWork.Holds(deep => () => Read("tests/a.cpp", Text(deep)), 300);

        var extract = Read("tests/a.cpp", Text(300));
        Assert.Equal(["cpp:f()"], Ids(extract, _ => true));
        Assert.Equal(300, extract.References.Count(reference => reference is { Kind: CodeEdgeKinds.Calls, Name: "TEST_CASE" }));
    }

    /// <summary>Asserts whether making a value of a type makes its field <c>w</c>, and a program's start the file's own variable <c>w</c>, each declared so after <paramref name="head"/>.</summary>
    private static void AssertMade(string head, string declared, bool made)
    {
        string[] field = made ? ["cpp:Holder.w"] : [];
        string[] variable = made ? ["cpp:src/a.cpp:w"] : [];

        Assert.Equal(field, Ids(Read("src/a.cpp", $"{head}struct Holder {{ {declared} }};\n"), node => node.WithHolder));
        Assert.Equal(variable, Ids(Read("src/a.cpp", $"{head}static {declared}\n"), node => node.WithProject));
    }

    private static FileExtract Read(string path, string text)
        => path.EndsWith(".c", StringComparison.Ordinal) ? new CExtractor().Extract(new CodeFileInput(path, text)) : new CppExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>Each place each literal of <paramref name="extract"/> is written, and whether it is part of a path there.</summary>
    private static List<(string Value, bool Joined)> Joined(FileExtract extract)
        => [.. (extract.Literals ?? []).SelectMany(literal => literal.Places.Select(place => (literal.Value, place.Joined)))];

    /// <summary>The ids of the nodes of <paramref name="extract"/> <paramref name="which"/> says yes to, in their order.</summary>
    private static IEnumerable<string> Ids(FileExtract extract, Func<ExtractNode, bool> which) => extract.Nodes.Where(which).Select(node => node.Id.Whole());

    /// <summary>
    /// The references <paramref name="extract"/> makes from the node <paramref name="id"/>, in order, a text each: its kind,
    /// name and line, how many arguments it gives in parentheses, what qualifies it, and a <c>?</c> where it is a probe.
    /// </summary>
    private static IEnumerable<string> Made(FileExtract extract, string id)
    {
        Assert.Single(extract.Nodes, node => node.Id == id);

        return extract.References.Where(reference => reference.From == id).Select(reference => string.Join(
            ' ',
            ((string?[])
            [
                reference.Kind, reference.Name, $"{reference.Line}", reference.Arity is { } arity ? $"({arity})" : null,
                reference.Qualifier?.Kind, extract.Written(reference.Qualifier), reference.Probe ? "?" : null,
            ]).OfType<string>()));
    }

    /// <summary>The files linked together, each read by C++'s implementation.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => new CodeGraphFile(file.Path, "cpp", Read(file.Path, file.Text)))]);
}
