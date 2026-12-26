namespace DssHarness.Tests;

/// <summary>
/// Stand-ins of the headers of GoogleTest, Catch2, doctest and Boost.Test: each macro written as the framework writes it as
/// far as what clang binds of a test goes - the class a test is and what it is built on, the function its body is, what tells
/// a suite's tests from another's and what gives them their cases - over a library that does nothing. A row over them says
/// what is bound; that the frameworks themselves are bound so is looked at over their own headers.
/// </summary>
internal static class ClangFrameworks
{
    /// <summary>Each header, by its path from the directory clang looks in.</summary>
    public static IReadOnlyList<(string Path, string Text)> Headers { get; } =
    [
        ("gtest/gtest.h", GoogleTest), ("gmock/gmock.h", "#pragma once\n#include <gtest/gtest.h>\n"),
        ("catch2/catch_test_macros.hpp", Catch2), ("catch2/catch_all.hpp", "#pragma once\n#include <catch2/catch_test_macros.hpp>\n"), ("catch2/catch.hpp", "#pragma once\n#include <catch2/catch_test_macros.hpp>\n"),
        ("catch2/generators/catch_generators.hpp", "#pragma once\nnamespace Catch { template <typename T, typename... Ts> T Generated(T, Ts...); }\n#define GENERATE(...) ::Catch::Generated(__VA_ARGS__)\n"),
        ("doctest.h", Doctest), ("doctest/doctest.h", "#pragma once\n#include <doctest.h>\n"),
        ("boost/test/unit_test.hpp", Boost), ("boost/test/included/unit_test.hpp", "#pragma once\n#include <boost/test/unit_test.hpp>\n"),
        ("boost/test/data/test_case.hpp", BoostData), ("boost/test/data/monomorphic.hpp", "#pragma once\n#include <boost/test/data/test_case.hpp>\n"),
        ("boost/test/parameterized_test.hpp", "#pragma once\n#include <boost/test/unit_test.hpp>\n"), ("boost/mpl/list.hpp", "#pragma once\nnamespace boost { namespace mpl { template <typename... Ts> struct list {}; } }\n"),

        // A library's of the project's, no test framework.
        ("bench/bench.h", "#pragma once\n#define BENCH_CASE(name) void name()\n"),

        .. OfOtherSystems,
    ];

    /// <summary>Headers Windows has none of, by what a fixture asks of them; on any other system its own are read.</summary>
    private static IReadOnlyList<(string Path, string Text)> OfOtherSystems
        => !OperatingSystem.IsWindows() ? []
            :
            [
                ("dirent.h", "#pragma once\n#ifdef __cplusplus\nextern \"C\" {\n#endif\ntypedef struct DIR DIR;\nDIR* opendir(const char* name);\n#ifdef __cplusplus\n}\n#endif\n"),
                ("glob.h", "#pragma once\n#ifdef __cplusplus\nextern \"C\" {\n#endif\ntypedef struct { char** gl_pathv; } glob_t;\nint glob(const char* pattern, int flags, int (*error)(const char*, int), glob_t* found);\n#ifdef __cplusplus\n}\n#endif\n"),
            ];

    private const string GoogleTest = """
        #pragma once
        namespace testing {
        class Test {
         public:
          virtual ~Test();
          static void SetUpTestSuite();
          static void TearDownTestSuite();
         protected:
          virtual void SetUp();
          virtual void TearDown();
         private:
          virtual void TestBody() = 0;
        };
        template <typename T> class WithParamInterface {
         public:
          typedef T ParamType;
          static const T& GetParam();
        };
        template <typename T> class TestWithParam : public Test, public WithParamInterface<T> {};
        class Environment { public: virtual ~Environment(); virtual void SetUp(); virtual void TearDown(); };
        Environment* AddGlobalTestEnvironment(Environment*);
        void InitGoogleTest(int*, char**);
        void InitGoogleTest();
        template <typename... Ts> struct Types {};
        template <typename T> struct Pair { T both[2]; };
        template <typename I> struct Back { I at; int operator*() const { I one = at; return *--one; } Back& operator++() { --at; return *this; } bool operator!=(const Back& other) const { return at != other.at; } };
        template <typename R> struct View { R* at; auto begin() const { return at->begin(); } auto end() const { return at->end(); } };
        template <typename...> using Void = void;
        struct Sized { int count; int size() const { return count; } };
        template <typename I> struct Between { I first; I last; I begin() const { return first; } I end() const { return last; } };
        struct TestInfo;
        struct State { bool Add(const char*); const char* Verify(const char*); };
        template <typename T> struct Holder { void Pattern(void* (*)()); int Cases(void (*)()); };
        template <typename T> Holder<T>& HolderOf(const char*);
        template <typename T> void* Make() { return new T(); }
        template <typename... Ts> int Given(Ts...);
        template <typename F> TestInfo* Register(const char*, const char*, void* (*)());
        template <template <typename> class F, typename T> struct Typed { template <template <typename> class C> static bool Register(const char*); };
        struct FactoryBase { virtual Test* Create() = 0; };
        template <typename C> struct Factory : FactoryBase { Test* Create() override { return new C; } };
        bool Take(FactoryBase*);
        template <template <typename> class F, typename... Ts> struct Typed<F, Types<Ts...>> {
          template <template <typename> class C> static bool Register(const char*) { bool all[] = {Take(new Factory<C<Ts>>)...}; return all[0]; }
        };
        template <template <typename> class... Ts> struct Templates {};
        template <template <typename> class F, typename A, typename T> struct TypedSuite { static bool Register(State*, const char*); };
        template <typename... Ts> int Values(Ts...);
        template <typename T> int Range(T, T);
        template <typename... Ts> int Combine(Ts...);
        template <typename T> struct TestParamInfo { T param; decltype(sizeof 0) index; };
        struct PrintToStringParamName { template <typename T> const char* operator()(const TestParamInfo<T>&) const; };
        struct Message { template <typename T> Message& operator<<(const T&); };
        struct Fatal { void operator=(const Message&) const; };
        struct Out {};
        Out& operator<<(Out&, int);
        namespace internal {
        template <typename T> void Print(const T& value);
        struct Printer { template <typename T> static auto Shown(Out& out, const T& value, int) -> decltype(out << value, void()) { out << value; } template <typename T> static void Shown(Out&, const T&, long) {} };
        template <typename A, typename B> bool CmpHelperEQ(const A& a, const B& b) { if (a == b) return true; Print(a); Print(b); return false; }
        struct EqHelper { template <typename A, typename B> static bool Compare(const A& a, const B& b) { return CmpHelperEQ(a, b); } };
        template <typename T> void Print(const T& value) { Out out; Printer::Shown(out, value, 0); }
        }
        }
        int RUN_ALL_TESTS();
        #define GTEST_CLASS_(s, n) s##_##n##_Test
        #define GTEST_TEST_(s, n, parent) \
          class GTEST_CLASS_(s, n) : public parent { \
            void TestBody() override; \
            static ::testing::TestInfo* const test_info_; \
          }; \
          ::testing::TestInfo* const GTEST_CLASS_(s, n)::test_info_ = ::testing::Register<parent>(#s, #n, &::testing::Make<GTEST_CLASS_(s, n)>); \
          void GTEST_CLASS_(s, n)::TestBody()
        #define GTEST_TEST(s, n) GTEST_TEST_(s, n, ::testing::Test)
        #define TEST(s, n) GTEST_TEST(s, n)
        #define GTEST_TEST_F(s, n) GTEST_TEST_(s, n, s)
        #define TEST_F(s, n) GTEST_TEST_F(s, n)
        #define FRIEND_TEST(s, n) friend class GTEST_CLASS_(s, n)
        #define TEST_P(s, n) \
          class GTEST_CLASS_(s, n) : public s { \
            void TestBody() override; \
            static int Add() { ::testing::HolderOf<s>(#s).Pattern(&::testing::Make<GTEST_CLASS_(s, n)>); return 0; } \
            static int dummy_; \
          }; \
          int GTEST_CLASS_(s, n)::dummy_ = GTEST_CLASS_(s, n)::Add(); \
          void GTEST_CLASS_(s, n)::TestBody()
        #define INSTANTIATE_TEST_SUITE_P(p, s, ...) \
          static void gtest_##p##s##_EvalGenerator_() { ::testing::Given(__VA_ARGS__); } \
          static int gtest_##p##s##_dummy_ = ::testing::HolderOf<s>(#s).Cases(&gtest_##p##s##_EvalGenerator_)
        #define INSTANTIATE_TEST_CASE_P INSTANTIATE_TEST_SUITE_P
        #define GTEST_ALLOW_UNINSTANTIATED_PARAMETERIZED_TEST(s) static const char* const gtest_allow_ignore_##s = #s
        #define TYPED_TEST_SUITE(s, types, ...) typedef types gtest_type_params_##s##_
        #define TYPED_TEST_CASE TYPED_TEST_SUITE
        #define TYPED_TEST(s, n) \
          template <typename gtest_TypeParam_> class GTEST_CLASS_(s, n) : public s<gtest_TypeParam_> { \
            typedef s<gtest_TypeParam_> TestFixture; \
            typedef gtest_TypeParam_ TypeParam; \
            void TestBody() override; \
          }; \
          static bool gtest_##s##_##n##_registered_ = ::testing::Typed<s, gtest_type_params_##s##_>::Register<GTEST_CLASS_(s, n)>(#n); \
          template <typename gtest_TypeParam_> void GTEST_CLASS_(s, n)<gtest_TypeParam_>::TestBody()
        #define TYPED_TEST_SUITE_P(s) static ::testing::State gtest_typed_test_suite_p_state_##s##_
        #define TYPED_TEST_CASE_P TYPED_TEST_SUITE_P
        #define TYPED_TEST_P(s, n) \
          namespace gtest_suite_##s##_ { \
          template <typename gtest_TypeParam_> class n : public s<gtest_TypeParam_> { \
            typedef s<gtest_TypeParam_> TestFixture; \
            typedef gtest_TypeParam_ TypeParam; \
            void TestBody() override; \
          }; \
          static bool gtest_##n##_defined_ = gtest_typed_test_suite_p_state_##s##_.Add(#n); \
          } \
          template <typename gtest_TypeParam_> void gtest_suite_##s##_::n<gtest_TypeParam_>::TestBody()
        #define REGISTER_TYPED_TEST_SUITE_P(s, ...) \
          namespace gtest_suite_##s##_ { typedef ::testing::Templates<__VA_ARGS__> gtest_AllTests_; } \
          static const char* const gtest_registered_test_names_##s##_ = gtest_typed_test_suite_p_state_##s##_.Verify(#__VA_ARGS__)
        #define REGISTER_TYPED_TEST_CASE_P REGISTER_TYPED_TEST_SUITE_P
        #define INSTANTIATE_TYPED_TEST_SUITE_P(p, s, types, ...) \
          static bool gtest_##p##_##s = ::testing::TypedSuite<s, gtest_suite_##s##_::gtest_AllTests_, types>::Register(&gtest_typed_test_suite_p_state_##s##_, #s)
        #define INSTANTIATE_TYPED_TEST_CASE_P INSTANTIATE_TYPED_TEST_SUITE_P
        #define EXPECT_EQ(a, b) (void)::testing::internal::EqHelper::Compare(a, b)
        #define ASSERT_EQ(a, b) EXPECT_EQ(a, b)
        #define EXPECT_GT(a, b) (void)((a) > (b))
        #define GTEST_FATAL_ return ::testing::Fatal() = ::testing::Message()
        #define FAIL() GTEST_FATAL_
        #define GTEST_SKIP() GTEST_FATAL_
        #define EXPECT_TRUE(a) (void)(a)
        #define ASSERT_TRUE(a) (void)(a)
        #define EXPECT_FALSE(a) (void)!(a)

        """;

    /// <summary>What a framework that is given `a == b` whole takes it apart by: the left half, held, and compared with the right in a function of the framework's.</summary>
    private const string Halves = """
        #ifndef TESTS_HALVES
        #define TESTS_HALVES
        namespace halves {
        template <typename A, typename B> bool same(const A& a, const B& b) { return a == b; }
        template <typename A> struct Left {
          const A& value;
          template <typename B> bool operator==(const B& other) const { return same(value, other); }
          template <typename B> bool operator>(const B& other) const { return value > other; }
        };
        struct Taken {
          template <typename A> Left<A> operator<=(const A& value) const { return {value}; }
          template <typename A> Left<A> operator->*(const A& value) const { return {value}; }
        };
        }
        #endif
        """;

    private const string Joined = $$"""
        #define TESTS_JOIN2(a, b) a##b
        #define TESTS_JOIN(a, b) TESTS_JOIN2(a, b)
        #define TESTS_ONE(name) TESTS_JOIN(name, __LINE__)
        {{Halves}}
        """;

    private const string Catch2 = $$"""
        #pragma once
        {{Joined}}
        namespace Catch {
        struct Names { Names(const char* = "", const char* = ""); };
        struct Registrar { Registrar(void (*)(), Names); template <typename C> Registrar(void (C::*)(), Names) {} };
        class Session { public: int run(int, char**); int run(); };
        bool Section(const char*);
        void Ended(const char* = "");
        }
        #define TEST_CASE(...) \
          static void TESTS_ONE(CATCH2_INTERNAL_TEST_)(); \
          namespace { ::Catch::Registrar TESTS_ONE(autoRegistrar)(&TESTS_ONE(CATCH2_INTERNAL_TEST_), ::Catch::Names{__VA_ARGS__}); } \
          static void TESTS_ONE(CATCH2_INTERNAL_TEST_)()
        #define SCENARIO(...) TEST_CASE("Scenario: " __VA_ARGS__)
        #define TEST_CASE_METHOD(c, ...) \
          namespace { struct TESTS_ONE(CATCH2_INTERNAL_TEST_) : c { void test(); }; \
          ::Catch::Registrar TESTS_ONE(autoRegistrar)(&TESTS_ONE(CATCH2_INTERNAL_TEST_)::test, ::Catch::Names{__VA_ARGS__}); } \
          void TESTS_ONE(CATCH2_INTERNAL_TEST_)::test()
        #define SCENARIO_METHOD(c, ...) TEST_CASE_METHOD(c, "Scenario: " __VA_ARGS__)
        #define TEST_CASE_PERSISTENT_FIXTURE(c, ...) TEST_CASE_METHOD(c, __VA_ARGS__)
        #define METHOD_AS_TEST_CASE(m, ...) namespace { ::Catch::Registrar TESTS_ONE(autoRegistrar)(&m, ::Catch::Names{__VA_ARGS__}); }
        #define REGISTER_TEST_CASE(f, ...) namespace { ::Catch::Registrar TESTS_ONE(autoRegistrar)(&f, ::Catch::Names{__VA_ARGS__}); }
        #define SECTION(...) if (::Catch::Section(__VA_ARGS__))
        #define GIVEN(...) SECTION(__VA_ARGS__)
        #define WHEN(...) SECTION(__VA_ARGS__)
        #define THEN(...) SECTION(__VA_ARGS__)
        #define FAIL(...) ::Catch::Ended(__VA_ARGS__)
        #define SKIP(...) ::Catch::Ended(__VA_ARGS__)
        #define REQUIRE(...) (void)(::halves::Taken() <= __VA_ARGS__)
        #define CHECK(...) REQUIRE(__VA_ARGS__)

        """;

    private const string Doctest = $$"""
        #pragma once
        {{Joined}}
        namespace doctest {
        struct Decorated { Decorated(const char*); };
        struct test_suite { test_suite(const char*); };
        struct timeout { timeout(double); };
        struct skip { skip(bool = true); };
        struct description { description(const char*); };
        struct expected_failures { expected_failures(int); };
        template <typename D> Decorated operator*(Decorated, D);
        int regTest(void (*)(), Decorated);
        int regTest(void (*)());
        int setTestSuite(Decorated);
        class Context { public: Context(int, char**); int run(); };
        bool Section(const char*);
        void Ended(const char*);
        }
        #define TEST_CASE(d) \
          static void TESTS_ONE(DOCTEST_ANON_FUNC_)(); \
          static int TESTS_ONE(DOCTEST_ANON_VAR_) = ::doctest::regTest(&TESTS_ONE(DOCTEST_ANON_FUNC_), ::doctest::Decorated(d)); \
          static void TESTS_ONE(DOCTEST_ANON_FUNC_)()
        #define DOCTEST_TEST_CASE(d) TEST_CASE(d)
        #define SCENARIO(d) TEST_CASE("  Scenario: " d)
        #define TEST_CASE_FIXTURE(c, d) \
          namespace { struct TESTS_ONE(DOCTEST_ANON_CLASS_) : public c { void f(); }; } \
          static void TESTS_ONE(DOCTEST_ANON_FUNC_)() { TESTS_ONE(DOCTEST_ANON_CLASS_) v; v.f(); } \
          static int TESTS_ONE(DOCTEST_ANON_VAR_) = ::doctest::regTest(&TESTS_ONE(DOCTEST_ANON_FUNC_), ::doctest::Decorated(d)); \
          void TESTS_ONE(DOCTEST_ANON_CLASS_)::f()
        #define TEST_CASE_TEMPLATE(d, T, ...) \
          template <typename T> static void TESTS_ONE(DOCTEST_ANON_TMP_)(); \
          template <typename... Ts> struct TESTS_ONE(DOCTEST_ANON_ITERATOR_) { TESTS_ONE(DOCTEST_ANON_ITERATOR_)() { (void)::doctest::Decorated(d); int all[] = {(TESTS_ONE(DOCTEST_ANON_TMP_)<Ts>(), 0)...}; (void)all; } }; \
          static int TESTS_ONE(DOCTEST_ANON_VAR_) = (TESTS_ONE(DOCTEST_ANON_ITERATOR_)<__VA_ARGS__>(), 0); \
          template <typename T> static void TESTS_ONE(DOCTEST_ANON_TMP_)()
        #define TEST_CASE_TEMPLATE_DEFINE(d, T, id) \
          template <typename T> static void TESTS_ONE(DOCTEST_ANON_TMP_)(); \
          template <typename... Ts> struct id##ITERATOR { id##ITERATOR() { (void)::doctest::Decorated(d); int all[] = {(TESTS_ONE(DOCTEST_ANON_TMP_)<Ts>(), 0)...}; (void)all; } }; \
          template <template <typename...> class L, typename... Ts> static int id##APPLIED(L<Ts...>*) { return (id##ITERATOR<Ts...>(), 0); } \
          template <typename T> static void TESTS_ONE(DOCTEST_ANON_TMP_)()
        #define TEST_CASE_TEMPLATE_INVOKE(id, ...) static int TESTS_ONE(DOCTEST_ANON_VAR_) = (id##ITERATOR<__VA_ARGS__>(), 0)
        #define TEST_CASE_TEMPLATE_APPLY(id, ...) static int TESTS_ONE(DOCTEST_ANON_VAR_) = id##APPLIED(static_cast<__VA_ARGS__*>(nullptr))
        #define TEST_SUITE(d) \
          namespace TESTS_ONE(DOCTEST_ANON_SUITE_) { static int suite = ::doctest::setTestSuite(::doctest::Decorated(d)); } \
          namespace TESTS_ONE(DOCTEST_ANON_SUITE_)
        #define TEST_SUITE_BEGIN(d) static int TESTS_ONE(DOCTEST_ANON_VAR_) = ::doctest::setTestSuite(::doctest::Decorated(d))
        #define TEST_SUITE_END static int TESTS_ONE(DOCTEST_ANON_END_) = ::doctest::setTestSuite(::doctest::Decorated("")); typedef int TESTS_ONE(DOCTEST_ANON_FOR_SEMICOLON_)
        #define SUBCASE(d) if (::doctest::Section(d))
        #define GIVEN(d) SUBCASE(d)
        #define WHEN(d) SUBCASE(d)
        #define THEN(d) SUBCASE(d)
        #define FAIL(...) ::doctest::Ended(__VA_ARGS__)
        #define REQUIRE(...) (void)(::halves::Taken() <= __VA_ARGS__)
        #define CHECK(...) REQUIRE(__VA_ARGS__)

        """;

    private const string Boost = $$"""
        #pragma once
        {{Halves}}
        namespace boost { namespace unit_test {
        struct test_unit {};
        struct test_suite : test_unit { void add(test_unit*); };
        struct registrar { registrar(test_unit*); registrar(const char*); registrar(int); };
        template <typename T> void setup_conditional(T&);
        template <typename T> void teardown_conditional(T&);
        template <typename F> struct global_fixture { F fixture; };
        test_unit* make_test_case(void (*)(), const char*);
        template <typename C, typename D> test_unit* make_test_case(void (C::*)(), const char*, D) { return nullptr; }
        int unit_test_main(void*, int, char**);
        namespace framework { test_suite& master_test_suite(); }
        namespace decorator { struct description { description(const char*); int operator*() const; }; struct label { label(const char*); int operator*() const; }; struct depends_on { depends_on(const char*); int operator*() const; }; struct disabled { int operator*() const; }; }
        using decorator::description;
        using decorator::label;
        using decorator::depends_on;
        using decorator::disabled;
        }
        template <typename T> struct type {};
        template <typename T> struct shared_ptr { T* held; explicit shared_ptr(T* given) : held(given) {} };
        namespace unit_test {
        template <typename T, typename I> test_unit* make_test_case(void (*)(T), const char*, I, I);
        template <typename F, template <typename...> class L, typename... Ts> test_unit* make_test_cases(L<Ts...>*, const char*) { int all[] = {(F::run(static_cast<boost::type<Ts>*>(nullptr)), 0)...}; (void)all; return nullptr; }
        } }
        struct BOOST_AUTO_TEST_CASE_FIXTURE_NONE {};
        typedef BOOST_AUTO_TEST_CASE_FIXTURE_NONE BOOST_AUTO_TEST_CASE_FIXTURE;
        #define BOOST_AUTO_TEST_SUITE(n, ...) namespace n { static boost::unit_test::registrar n##_suite(#n);
        #define BOOST_FIXTURE_TEST_SUITE(n, F, ...) BOOST_AUTO_TEST_SUITE(n) typedef F BOOST_AUTO_TEST_CASE_FIXTURE;
        #define BOOST_AUTO_TEST_SUITE_END() }
        #define BOOST_FIXTURE_TEST_CASE(n, F, ...) \
          struct n : public F { void test_method(); }; \
          static void n##_invoker() { n t; boost::unit_test::setup_conditional(t); t.test_method(); boost::unit_test::teardown_conditional(t); } \
          static boost::unit_test::registrar n##_registrar(boost::unit_test::make_test_case(&n##_invoker, #n)); \
          void n::test_method()
        #define BOOST_AUTO_TEST_CASE(n, ...) BOOST_FIXTURE_TEST_CASE(n, BOOST_AUTO_TEST_CASE_FIXTURE)
        #define BOOST_GLOBAL_FIXTURE(F) static boost::unit_test::global_fixture<F> F##_global_fixture
        #define BOOST_TEST_GLOBAL_FIXTURE(F) BOOST_GLOBAL_FIXTURE(F)
        #define BOOST_TEST_CASE(f) boost::unit_test::make_test_case((f), #f)
        #define BOOST_CLASS_TEST_CASE(f, o) boost::unit_test::make_test_case((f), #f, (o))
        #define BOOST_TEST_CASE_NAME(f, d) boost::unit_test::make_test_case((f), d)
        #define BOOST_PARAM_TEST_CASE(f, b, e) boost::unit_test::make_test_case((f), #f, (b), (e))
        #define BOOST_TEST_DECORATOR(...)
        #define BOOST_AUTO_TEST_CASE_EXPECTED_FAILURES(n, count)
        #define BOOST_TEST_CASE_TEMPLATE_FUNCTION(n, T) \
          template <typename T> void n##_impl(boost::type<T>*); \
          struct n { template <typename U> static void run(boost::type<U>* given = nullptr) { n##_impl(given); } }; \
          template <typename T> void n##_impl(boost::type<T>*)
        #define BOOST_TEST_CASE_TEMPLATE(n, list) boost::unit_test::make_test_cases<n>(static_cast<list*>(nullptr), #n)
        #define BOOST_FIXTURE_TEST_CASE_TEMPLATE(n, T, list, F) \
          template <typename T> struct n : public F { void test_method(); }; \
          struct n##_invoker { template <typename U> static void run(boost::type<U>* = nullptr) { n<U> t; boost::unit_test::setup_conditional(t); t.test_method(); boost::unit_test::teardown_conditional(t); } }; \
          static boost::unit_test::registrar n##_registrar(boost::unit_test::make_test_cases<n##_invoker>(static_cast<list*>(nullptr), #n)); \
          template <typename T> void n<T>::test_method()
        #define BOOST_AUTO_TEST_CASE_TEMPLATE(n, T, list) BOOST_FIXTURE_TEST_CASE_TEMPLATE(n, T, list, BOOST_AUTO_TEST_CASE_FIXTURE)
        #define BOOST_TEST(...) (void)(::halves::Taken() ->* __VA_ARGS__)
        #define BOOST_CHECK(...) (void)(__VA_ARGS__)

        """;

    /// <summary>Boost's datasets: a case's body is a template of what each column gives it, by the names it is given, run once for each row.</summary>
    private const string BoostData = """
        #pragma once
        #include <boost/test/unit_test.hpp>
        namespace boost { namespace unit_test { namespace data {
        template <typename T> struct column { T* row; };
        template <typename A, typename B> struct columns { A one; B other; };
        column<int> xrange(int);
        template <typename C> column<typename C::value_type> make(const C&);
        template <typename A, typename B> columns<A, B> operator^(A, B);
        template <typename T, typename F> void each(column<T> all, F run) { run(*all.row); }
        template <typename A, typename B, typename F> void each(columns<A, B> all, F run) { run(*all.one.row, *all.other.row); }
        } } }
        #define TESTS_AT(a, b, c, d, name, ...) name
        #define TESTS_DATA(F, n, set) \
          static void n##_invoker() { boost::unit_test::data::each(set, [](const auto&... value) { n##Case t; boost::unit_test::setup_conditional(t); t.test_method(value...); boost::unit_test::teardown_conditional(t); }); } \
          static boost::unit_test::registrar n##_registrar(boost::unit_test::make_test_case(&n##_invoker, #n));
        #define TESTS_DATA1(F, n, set, x) \
          struct n##Case : public F { template <typename X> void test_method(const X& x); }; \
          TESTS_DATA(F, n, set) \
          template <typename X> void n##Case::test_method(const X& x)
        #define TESTS_DATA2(F, n, set, x, y) \
          struct n##Case : public F { template <typename X, typename Y> void test_method(const X& x, const Y& y); }; \
          TESTS_DATA(F, n, set) \
          template <typename X, typename Y> void n##Case::test_method(const X& x, const Y& y)
        #define TESTS_DATA0(F, n, set) TESTS_DATA1(F, n, set, sample)
        #define BOOST_DATA_TEST_CASE_F(F, ...) TESTS_AT(__VA_ARGS__, TESTS_DATA2, TESTS_DATA1, TESTS_DATA0, 0)(F, __VA_ARGS__)
        #define BOOST_DATA_TEST_CASE(...) BOOST_DATA_TEST_CASE_F(BOOST_AUTO_TEST_CASE_FIXTURE, __VA_ARGS__)

        """;
}
