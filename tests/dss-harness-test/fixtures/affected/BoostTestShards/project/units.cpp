// Boost.Test 1.92.0, header-only: the constructs whose printed names are in doubt: suites nested, with
// fixtures and decorators, templates, datasets of one and several columns, tests code makes of functions, and a name
// with the characters the runner replaces. No BOOST_TEST_MODULE: the tests code makes are added in
// init_unit_test_suite, as Boost documents for them, and the generated main calls it.
#include <boost/test/data/test_case.hpp>
#include <boost/test/data/monomorphic.hpp>
#include <boost/test/included/unit_test.hpp>
#include <boost/test/parameterized_test.hpp>
#include <boost/mpl/list.hpp>

#include <string>
#include <vector>

namespace data = boost::unit_test::data;
namespace utf = boost::unit_test;

namespace {

int add(int a, int b)
{
    return a + b;
}

struct Cart
{
    int count = 0;
};

struct Shop
{
    void sell() { BOOST_CHECK(true); }
};

void registered()
{
    BOOST_CHECK(true);
}

void with_value(int value)
{
    BOOST_CHECK(value > 0);
}

void odd()
{
    BOOST_CHECK(true);
}

int values[] = {1, 2};

std::vector<int> amounts{10, 20};
std::vector<int> totals_data{1, 2};
std::vector<std::string> names{"a", "b"};

boost::shared_ptr<Shop> made(new Shop);

typedef boost::mpl::list<int, char> Kinds;
typedef boost::mpl::list<int, long> Growth;

BOOST_TEST_CASE_TEMPLATE_FUNCTION(grows, T)
{
    T value{};
    BOOST_CHECK(sizeof(value) > 0);
}

} // namespace

BOOST_AUTO_TEST_SUITE(shop, * utf::label("slow"))

BOOST_AUTO_TEST_CASE(adds) { BOOST_CHECK(add(1, 2) == 3); }

BOOST_FIXTURE_TEST_SUITE(cart, Cart)

BOOST_TEST_DECORATOR(* utf::depends_on("shop/adds"))
BOOST_AUTO_TEST_CASE(holds) { BOOST_CHECK(count == 0); }

BOOST_FIXTURE_TEST_CASE(sells, Cart, * utf::disabled()) { BOOST_CHECK(false); }

BOOST_AUTO_TEST_CASE(decorated, * utf::label("fast") * utf::description("with decorators")) { BOOST_CHECK(true); }

BOOST_AUTO_TEST_SUITE_END()
BOOST_AUTO_TEST_SUITE_END()

BOOST_AUTO_TEST_CASE_TEMPLATE(sizes, T, Kinds)
{
    T value{};
    BOOST_CHECK(sizeof(value) > 0);
}

BOOST_FIXTURE_TEST_CASE_TEMPLATE(fills, T, Kinds, Cart) { BOOST_CHECK(true); }

BOOST_DATA_TEST_CASE(prices, data::xrange(3), index) { BOOST_CHECK(index >= 0); }

BOOST_DATA_TEST_CASE(pairs, data::xrange(2) ^ data::make(amounts), index, amount) { BOOST_CHECK(amount > index); }

BOOST_DATA_TEST_CASE_F(Cart, totals, data::make(totals_data)) { BOOST_CHECK(true); }

BOOST_DATA_TEST_CASE(named, data::make(names), name) { BOOST_CHECK(!name.empty()); }

BOOST_AUTO_TEST_CASE_EXPECTED_FAILURES(expected, 1)
BOOST_AUTO_TEST_CASE(expected) { BOOST_CHECK(false); }

BOOST_AUTO_TEST_CASE(fails) { BOOST_CHECK(false); }

BOOST_AUTO_TEST_CASE(outside_every_suite) { BOOST_CHECK(true); }

BOOST_AUTO_TEST_SUITE(outer)

BOOST_AUTO_TEST_SUITE(inner)

BOOST_AUTO_TEST_CASE(deep) { BOOST_CHECK(true); }

BOOST_AUTO_TEST_SUITE_END()
BOOST_AUTO_TEST_SUITE_END()

BOOST_TEST_GLOBAL_FIXTURE(Cart);

// What code makes of functions, added to the master suite, which has no name of its own: by the function's name, by a
// text, of a class's method, with parameters, of a template.
boost::unit_test::test_suite* init_unit_test_suite(int argc, char* argv[])
{
    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE(&registered));
    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE_NAME(&registered, "adds two"));
    boost::unit_test::framework::master_test_suite().add(BOOST_CLASS_TEST_CASE(&Shop::sell, made));
    boost::unit_test::framework::master_test_suite().add(BOOST_PARAM_TEST_CASE(&with_value, values, values + 2));
    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE_TEMPLATE(grows, Growth));
    boost::unit_test::framework::master_test_suite().add(BOOST_TEST_CASE_NAME(&odd, "a: b * c @ d + e ! f / g, h"));

    return 0;
}
