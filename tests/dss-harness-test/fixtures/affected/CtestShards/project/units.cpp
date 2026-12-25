// doctest 2.5.3, the constructs whose printed names are in doubt: a scenario's two spaces, a suite
// held in braces and one begun and ended, a suite a decorator says, fixtures, classes, templates invoked and applied,
// skips and expected failures, and names with what a filter reads as its own or that differ in case alone.
#include <doctest.h>

#include <tuple>

namespace {

int add(int a, int b)
{
    return a + b;
}

struct Cart
{
    int count = 0;
};

void registered()
{
    CHECK(true);
}

} // namespace

TEST_CASE("adds")
{
    CHECK(add(1, 2) == 3);
}

SCENARIO("a cart empties")
{
    GIVEN("a cart")
    {
        Cart cart;
        WHEN("it is cleared") { cart.count = 0; }
        THEN("it holds nothing") { CHECK(cart.count == 0); }
    }
}

TEST_SUITE("math")
{
    TEST_CASE("in a suite") { CHECK(true); }

    TEST_CASE("decorated" * doctest::timeout(5)) { CHECK(true); }

    TEST_SUITE("deep")
    {
        SCENARIO("nested scenario")
        {
            SUBCASE("once") { CHECK(true); }
            SUBCASE("twice") { CHECK(true); }
        }
    }
}

TEST_SUITE_BEGIN("begun" * doctest::description("a begun suite"));
TEST_CASE("in a begun suite") { CHECK(true); }
TEST_SUITE_END();

TEST_CASE("in a decorated suite" * doctest::test_suite("said by a decorator")) { CHECK(true); }

TEST_CASE_FIXTURE(Cart, "holds a fixture") { CHECK(count == 0); }

// TEST_CASE_CLASS("in a class") is left out: it does not compile with MSVC 14.52 and doctest 2.5.3, at namespace
// scope or in a class body, with either preprocessor (DOCTEST_ANON_VAR_n undeclared). Its name is a plain text.

TEST_CASE_TEMPLATE("sizes", T, int, double)
{
    T value{};
    CHECK(value == T{});
}

TEST_CASE_TEMPLATE_DEFINE("shapes", T, shapes_of)
{
    T value{};
    CHECK(sizeof(value) > 0);
}
TEST_CASE_TEMPLATE_INVOKE(shapes_of, char, long);
TEST_CASE_TEMPLATE_APPLY(shapes_of, std::tuple<float, short>);

TEST_CASE("skips" * doctest::skip("not today")) { FAIL("it ran"); }

TEST_CASE("expected failure" * doctest::expected_failures(1)) { CHECK(1 == 2); }

TEST_CASE("fails") { CHECK(1 == 2); }

// What the test-case filter reads as its own, or what it cannot tell apart: wildcards, the separator, case.
TEST_CASE("with a, comma and \\ backslash") { CHECK(true); }
TEST_CASE("with * stars? and") { CHECK(true); }
TEST_CASE("Adds") { CHECK(true); }
TEST_CASE("a \"quoted\" name") { CHECK(true); }
TEST_CASE("with : colons and / slashes") { CHECK(true); }

// Names over two lines and beyond ASCII, as the graph reads them whatever the file's line endings.
TEST_CASE(R"(over
two lines)") { CHECK(true); }
TEST_CASE("caf\xc3\xa9 \xe2\x9c\x93") { CHECK(true); }

TEST_SUITE("same")
{
    TEST_CASE("twice") { CHECK(true); }
}
TEST_SUITE("other")
{
    TEST_CASE("twice") { CHECK(true); }
}
