using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>C++'s implementation over the structural scanner, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class CppExtractorTests : CodeGraphExtractorContractTests<CppExtractor>
{
    internal const string ShapeHeader = """
        #pragma once
        #include <string>
        #include <memory>

        namespace shapes {

        /// A figure on a plane.
        class Shape {
        public:
            explicit Shape(std::string name);
            virtual ~Shape() = default;
            virtual double area() const = 0;
            const std::string& name() const { return name_; }
            void draw(class Canvas& canvas, int times = 1);

        protected:
            static void log(const std::string& text);

        private:
            std::string name_;
        };

        class Circle final : public Shape {
        public:
            explicit Circle(double radius);
            double area() const override;

        private:
            double radius_;
        };

        }  // namespace shapes
        """;

    internal const string Shape = """
        #include "shapes/shape.hpp"
        #include "canvas.hh"

        namespace shapes {

        Shape::Shape(std::string name) : name_(std::move(name)) {}

        void Shape::draw(Canvas& canvas, int times)
        {
            canvas.plot(times);
            log(name());
            this->log("again");
        }

        void Shape::log(const std::string& text)
        {
            auto raw = R"x(not ) a "call(" here)x";
            std::printf("%s\n", text.c_str());
        }

        Circle::Circle(double radius) : Shape("circle"), radius_{radius} {}

        double Circle::area() const { return square(radius_) * 3.14; }

        }  // namespace shapes
        """;

    internal const string CanvasHeader = """
        namespace shapes {
        class Canvas {
        public:
            void plot(int count);
            template <typename T> T scaled(T value) const { return value * 2; }
        };
        }
        """;

    internal const string Canvas = """
        #include "canvas.hh"
        #include <functional>

        namespace shapes {

        void Canvas::plot(int count)
        {
            std::function<void(int)> each = [](int) {};
            each(count);
            Canvas* other = new Canvas();
            other->plot(count - 1);
            Canvas copy;
            copy.scaled(count);
            hidden(count);
        }

        }
        """;

    internal const string Math = """
        #include "canvas.hh"

        double square(double value) { return value * value; }

        namespace {
        int hidden(int x) { return x; }
        }

        static int counter = 0;
        """;

    internal const string Main = """
        #include "shapes/shape.hpp"
        #include "shapes/legacy.h"
        using namespace shapes;

        #if defined(FAST)
        static int mode() { return 1; }
        #elif defined(SLOW)
        static int mode() { return 2; }
        #endif

        int main(int argc, char** argv)
        {
            Circle circle(2.0);
            circle.draw(*new Canvas(), argc);
            std::unique_ptr<Shape> owned = std::make_unique<Circle>(1.0);
            owned->area();
            return legacy::answer() + detail::twice(1) + clamp_to(argc, mode());
        }

        TEST(Shapes, Area) { EXPECT_EQ(1, 1); }
        """;

    internal const string Detail = """
        namespace shapes::detail {
        template <class T>
        T twice(T value) { return value + value; }
        }
        """;

    internal const string Inline = """
        inline int clamp_to(int value, int most) { return value > most ? most : value; }
        """;

    internal const string Box = """
        namespace shapes {
        template <class T> struct Box { T value; enum class Fill { Empty, Full }; };
        }
        """;

    internal const string Legacy = """
        namespace legacy { int answer(); }
        """;

    internal const string ShapeFixture = """
        #pragma once
        #include <gtest/gtest.h>

        namespace shapes {

        class Traced {
        protected:
            void trace(int step);
        };

        class ShapeTest : public ::testing::TestWithParam<int>, public Traced {
        protected:
            void SetUp() override;
            int corners() const { return GetParam(); }
        };

        }
        """;

    internal const string ShapeTest = """
        #include "shape_fixture.hpp"

        namespace shapes {
        namespace {

        TEST_P(ShapeTest, HasCorners)
        {
            trace(1);
            EXPECT_EQ(GetParam(), corners());
        }

        }
        }
        """;

    internal const string ShapeCases = """
        #include "shape_fixture.hpp"

        namespace shapes {

        int sides(int count) { return count; }

        INSTANTIATE_TEST_SUITE_P(Small, ShapeTest, ::testing::Values(sides(3)));

        }
        """;

    /// <summary>
    /// A call is qualified by its receiver where the file says what it is: <c>this</c>; the type a parameter or a variable
    /// is declared with - through a pointer, a smart pointer, <c>new</c> or a type's name after <c>auto</c>; else the value
    /// itself, by its chain of names, or a value of no said type; a scope's or a type's name before <c>::</c> a type's or a scope's, never a value's.
    /// </summary>
    [Fact]
    public void ACall_IsQualifiedByWhatItsReceiverIs_WhereTheFileSays()
    {
        var extract = Read("car.cc", """
            #include <memory>
            namespace app {
            void Car::drive(Engine& engine, Engine* spare)
            {
                engine.start();
                spare->start();
                motor.start();
                this->motor.start();
                auto made = new Engine();
                made->start();
                auto copy = Engine();
                copy.start();
                std::unique_ptr<Engine> owned;
                owned->start();
                lookup().start();
                other.thing.start();
                Engine::make();
                app::helper();
                this->stop();
            }
            }
            """);

        Assert.Equal(
            [
                (5, "type", "Engine"), (6, "type", "Engine"), (7, "value", "motor"), (8, "value", "motor"), (10, "type", "Engine"), (12, "type", "Engine"),
                (14, "type", "Engine"), (15, "value", null), (16, "value", "other.thing"), (17, "type", "Engine"), (18, "type", "app"), (19, "this", null),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls && reference.Name is "start" or "make" or "helper" or "stop")
                .Select(reference => (reference.Line, reference.Qualifier?.Kind, extract.Written(reference.Qualifier))));
    }

    /// <summary>A call's arity is its commas at its own depth: none inside a nested group, a lambda, or a type's arguments a call or a qualified name follows; a comparison's are commas.</summary>
    [Fact]
    public void ACallsArity_CountsOnlyItsOwnCommas()
    {
        var extract = Read("a.cc", """
            void f() {
                g(std::pair<int, int>(1, 2), x);
                h<int, long>(1);
                k(a < b, c > d);
                m([](int a, int b) { return a; }, 3);
            }
            """);

        Assert.Equal(
            [("g", 2), ("pair", 2), ("h", 1), ("k", 2), ("m", 2)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Arity ?? -1)));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>A member's id is its type's, its name and its parameters' types - a const member marked - so overloads, operators, constructors and the destructor are each their own, with their kind and arity.</summary>
    [Fact]
    public void AMembersId_IsItsTypes_ItsName_AndItsParametersTypes()
    {
        var extract = Read("v.hpp", """
            struct V {
                V();
                V(int x, int y = 0);
                ~V();
                int size() const;
                int size();
                V& operator+=(const V& other);
                V& operator=(const V&) = default;
                bool operator<(const V& other) const;
                V& operator<<=(int n) { return *this; }
                explicit operator bool() const;
                int operator()(int) const;
            };
            """);

        Assert.Equal(
            [
                ("cpp:V.V()", "constructor", 0, 0), ("cpp:V.V(int,int)", "constructor", 1, 2), ("cpp:V.~V()", "destructor", 0, 0),
                ("cpp:V.size()const", "method", 0, 0), ("cpp:V.size()", "method", 0, 0), ("cpp:V.operator+=(const V&)", "operator", 1, 1),
                ("cpp:V.operator=(const V&)", "operator", 1, 1), ("cpp:V.operator<(const V&)const", "operator", 1, 1), ("cpp:V.operator<<=(int)", "operator", 1, 1),
                ("cpp:V.operator bool()const", "operator", 0, 0), ("cpp:V.operator()(int)const", "operator", 1, 1),
            ],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Id.Whole(), node.SubKind, node.MinArity ?? -1, node.MaxArity ?? -1)));
        Assert.Equal(
            ["cpp:V.operator=(const V&)", "cpp:V.operator<<=(int)"],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member && !node.Prototype).Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// A conversion's operator is named by its type however many tokens the type takes - thirty here, a template's commas
    /// among them - read back to the <c>operator</c> over what the grammar lets a type hold, never over a count of tokens.
    /// </summary>
    [Fact]
    public void AThirtyTokenConversionOperator_IsNamed()
    {
        var extract = Read("v.hpp", """
            struct V {
                operator const std::map<std::string, std::vector<std::pair<std::size_t, std::int64_t>>, Less>&() const;
            };
            """);

        Assert.Equal(
            [("cpp:V.operator const std::map<std::string,std::vector<std::pair<std::size_t,std::int64_t>>,Less>&()const", "operator", 0, 0)],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Id.Whole(), node.SubKind, node.MinArity ?? -1, node.MaxArity ?? -1)));
    }

    /// <summary>
    /// A list of a template's arguments a thousand tokens long is a list of them, its end found however far it is: the
    /// call it follows is a call, and each of its five hundred types a reference, in the order written.
    /// </summary>
    [Fact]
    public void AThousandTokenTypeArgumentList_IsRead()
    {
        // The types are lowercase: a name in capitals the reader reads as a macro's, and a macro names no type.
        var types = Enumerable.Range(0, 500).Select(at => $"w{at}").ToList();
        var extract = Read("m.cc", $"void f(int x) {{\n    make<{string.Join(", ", types)}>(x);\n}}\n");

        Assert.Empty(extract.Dynamic);
        Assert.Equal(
            [("cpp:f(int)", CodeEdgeKinds.Calls, "make", (int?)1), .. types.Select(type => ("cpp:f(int)", CodeEdgeKinds.References, type, (int?)null))],
            extract.References.Select(reference => (reference.From.Whole(), reference.Kind, reference.Name, reference.Arity)));
    }

    /// <summary>
    /// What an anonymous namespace declares, and what a namespace's <c>static</c> does, is its file's alone - its path in
    /// its id - and a type there keeps its members in its own scope, closed; a member defined outside the type is in it.
    /// </summary>
    [Fact]
    public void WhatAnAnonymousNamespaceDeclares_IsItsFilesAlone()
    {
        var extract = Read("x.cc", """
            namespace {
            struct Local { void run(); };
            void Local::run() {}
            int helper() { return 0; }
            }
            static int count;
            namespace app { static void tick() {} }
            """);

        Assert.Equal("file:x.cc", Node(extract, "cpp:x.cc:Local").Scope);
        Assert.Equal("Local", Node(extract, "cpp:x.cc:Local.run()").Scope);
        Assert.False(Node(extract, "cpp:x.cc:Local.run()").Prototype);
        Assert.True(Node(extract, "cpp:x.cc:Local.run()~2").Prototype);
        Assert.Equal("file:x.cc", Node(extract, "cpp:x.cc:helper()").Scope);
        Assert.Equal("file:x.cc", Node(extract, "cpp:x.cc:count").Scope);
        Assert.Equal("file:x.cc", Node(extract, "cpp:x.cc:app.tick()").Scope);
        Assert.Contains(extract.Scopes, scope => scope is { Open: false } && scope.Name.Is("Local"));
        Assert.Contains(extract.Scopes, scope => scope is { Open: false } && scope.Name.Is("file:x.cc"));
    }

    /// <summary>A constructor's initializers call what their arguments call, and the members and bases they name are no calls.</summary>
    [Fact]
    public void AConstructorsInitializers_CallWhatTheirArgumentsCall()
    {
        var extract = Read("a.cc", "A::A(int x) : Base(x), b_(make(x)), c_{other(x)} { body(); }\n");

        Assert.Equal(["make", "other", "body"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));
        Assert.Equal("constructor", Node(extract, "cpp:A.A(int)").SubKind);
    }

    /// <summary>A call through a <c>std::function</c>, a function pointer or a pointer to a member is marked dynamic and makes no reference.</summary>
    [Fact]
    public void ACallThroughAFunctionObjectOrAPointer_IsDynamic()
    {
        var extract = Read("r.cc", """
            #include <functional>
            void run(std::function<void()> done, void (*cb)(int), int (Obj::*pm)(int), Obj* o)
            {
                done();
                cb(1);
                (o->*pm)(2);
                real();
            }
            """);

        Assert.Equal(
            [(4, "a call through the function pointer done"), (5, "a call through the function pointer cb"), (6, "a call through a pointer to a member")],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)));
        Assert.Equal(Enumerable.Repeat(CFamilyReading.PointerCall, 3), extract.Dynamic.Select(dynamic => dynamic.Kind));
        CodeGraphContract.Signed(new CppExtractor(), extract, "r.cc");
        Assert.Equal(["real"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));
    }

    /// <summary>
    /// <c>using namespace</c> and <c>using enum</c> import a scope, <c>using X::y</c> the scope with its one name, a namespace
    /// alias the scope through its name, and <c>using N = T</c> is a type that references <c>T</c>.
    /// </summary>
    [Fact]
    public void Usings_AreImports_AndAnAliasIsAType()
    {
        var extract = Read("u.cc", """
            using namespace app::core;
            using app::util::helper;
            namespace fs = app::files;
            using enum app::Color;
            using Name = app::Text;
            """);

        Assert.Equal(
            [
                new ExtractImport(CodeImportForms.Scope, "app.core", 1),
                new ExtractImport(CodeImportForms.Scope, "app.util", 2) { Show = ["helper"] },
                new ExtractImport(CodeImportForms.Scope, "app.files", 3) { Prefix = "fs" },
                new ExtractImport(CodeImportForms.Scope, "app.Color", 4),
            ],
            extract.Imports,
            ImportComparer.Instance);
        Assert.Equal("alias", Node(extract, "cpp:Name").SubKind);
        Assert.Contains(extract.References, reference => reference is { Kind: CodeEdgeKinds.References, Name: "Text" } && reference.From.Is("cpp:Name") && reference.Qualifier!.Name!.Is("app"));
    }

    /// <summary>A raw string, whatever its prefix and delimiter, is never read as code.</summary>
    [Fact]
    public void ARawString_IsNeverReadAsCode()
    {
        var extract = Read("s.cc", """
            void f() {
                auto a = R"(x(1))";
                auto b = R"delim( ) "y(2)" )delim";
                auto c = u8R"(z(3)
            w(4))";
                real();
            }
            """);

        Assert.Equal(["real"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));
    }

    /// <summary>A class's bases are inherited by their names, the scopes before them their qualifiers, a template's arguments passed over; a template's own parameters are no types it references.</summary>
    [Fact]
    public void ABaseList_IsInherited_AndATemplatesParametersAreNoTypes()
    {
        var extract = Read("d.hpp", """
            template <class T, int N = 3>
            class D : public Base<int, std::vector<T>>, private ns::Other {
                T value;
                T get(T other) const;
            };
            """);

        Assert.Equal(
            [("Base", null), ("Other", "ns")],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Inherits).Select(reference => (reference.Name, reference.Qualifier?.Name)));
        Assert.DoesNotContain(extract.References, reference => reference.Name == "T");
        Assert.Null(Node(extract, "cpp:D.value").ValueType);
        Assert.Contains("template", Node(extract, "cpp:D").Modifiers);
    }

    /// <summary>
    /// A call through a function-pointer field of a type the file defines is marked dynamic - by itself in a member of the
    /// type, through <c>this</c>, or on a value of the type, a field declared after the member among them - and a function
    /// of the field's name elsewhere is still called by it.
    /// </summary>
    [Fact]
    public void ACallThroughAFunctionPointerField_IsDynamic_AndHidesNoFunctionOfItsName()
    {
        var extract = Read("o.cc", """
            #include <functional>
            struct Obj {
                int (*read)(int);
                std::function<void()> cb_;
                void go() { cb_(); this->cb_(); read(1); later(); }
                void (*later)();
            };
            void use(Obj* o) { o->read(3); }
            int read(int);
            void top() { read(2); }
            """);

        Assert.Equal(
            [(5, "a call through the function pointer cb_"), (5, "a call through the function pointer cb_"), (5, "a call through the function pointer later"), (5, "a call through the function pointer read"), (8, "a call through the function pointer read")],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)).Order());
        Assert.Equal(Enumerable.Repeat(CFamilyReading.PointerCall, 5), extract.Dynamic.Select(dynamic => dynamic.Kind));
        CodeGraphContract.Signed(new CppExtractor(), extract, "o.cc");
        Assert.Equal(["read"], extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Calls } && reference.From.Is("cpp:top()")).Select(reference => reference.Name));
        Assert.DoesNotContain(extract.References, reference => reference.Kind == CodeEdgeKinds.Calls && (reference.From.Is("cpp:Obj.go()") || reference.From.Is("cpp:use(Obj*)")));
    }

    /// <summary>A function with a trailing return type is read whole, its body the brace after the type, and the next declaration is its own.</summary>
    [Fact]
    public void ATrailingReturnType_EndsBeforeTheBody()
    {
        var extract = Read("t.cc", "auto f() -> int { return g(); }\nint h() { return k(); }\nauto m() -> std::string { return n(); }\n");

        Assert.Equal([("cpp:f()", "g", 1), ("cpp:h()", "k", 2), ("cpp:m()", "n", 3)], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.From.Whole(), reference.Name, reference.Line)));
        Assert.Equal((1, 1), (Node(extract, "cpp:f()").Start, Node(extract, "cpp:f()").End));
    }

    /// <summary>A parameter pack takes any number of arguments, as C's <c>...</c> does, its type's own packs inside its arguments no pack of the function's.</summary>
    [Fact]
    public void AParameterPack_TakesAnyNumber()
    {
        var extract = Read("p.hpp", """
            template <class... A> void log(const char* f, A... args);
            template <class... A> void one(std::tuple<A...> t);
            """);

        Assert.Equal((1, -1), (Node(extract, "cpp:log(const char*,A...)").MinArity ?? -1, Node(extract, "cpp:log(const char*,A...)").MaxArity ?? -1));
        Assert.Equal((1, 1), (Node(extract, "cpp:one(std::tuple<A...>)").MinArity ?? -1, Node(extract, "cpp:one(std::tuple<A...>)").MaxArity ?? -1));
    }

    /// <summary>A name and its arguments with a literal among them, at a file's or a namespace's scope, is a variable its type makes - no prototype.</summary>
    [Fact]
    public void AVariableMadeWithArguments_IsNoPrototype()
    {
        var extract = Read("v.cc", """
            static Logger logger("app");
            Foo foo(1, 2);
            int f(int a = 3);
            """);

        Assert.Equal(
            [("cpp:f(int)", "function"), ("cpp:foo", "variable"), ("cpp:v.cc:logger", "variable")],
            extract.Nodes.Select(node => (node.Id.Whole(), node.SubKind)).Order());
        Assert.Equal("Logger", Node(extract, "cpp:v.cc:logger").ValueType);
    }

    /// <summary>
    /// A variable a template's type makes with its arguments is no call - where it begins a statement, an <c>if</c>'s
    /// first among them - and a comparison that looks a template's arguments is no type, where its name begins neither.
    /// </summary>
    [Fact]
    public void AVariableOfATemplatesType_IsNoCall()
    {
        var extract = Read("l.cc", """
            void f() {
                std::lock_guard<std::mutex> lock(m);
                std::vector<int> v(10);
                if (a < b && c > d(x)) {}
                check(i < n, j > limit(k));
                if (a < b, c > e(x)) {}
                if (std::unique_lock<std::mutex> held(m); ready) { held.unlock(); }
            }
            """);

        Assert.Equal(["check", "d", "e", "limit", "unlock"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Type, "std.unique_lock"), Assert.Single(extract.References, reference => reference.Name == "unlock").Qualifier);
    }

    /// <summary>An enumeration's enumerators are read past a directive at its start, and past a type's arguments' commas in a value.</summary>
    [Fact]
    public void Enumerators_AreReadPastDirectivesAndTypesArguments()
    {
        var extract = Read("e.hpp", """
            enum E {
            #ifdef X
                A,
            #endif
                B = Foo<int, long>::value,
                C
            };
            """);

        Assert.Equal(["cpp:A", "cpp:B", "cpp:C"], extract.Nodes.Where(node => node.SubKind == "enumerator").Select(node => node.Id.Whole()));
    }

    /// <summary><c>namespace a::b</c> is a part of <c>a</c> holding a part of <c>b</c>: one node each with <c>namespace a { namespace b {} }</c>.</summary>
    [Fact]
    public void ANestedNamespaceWrittenAtOnce_IsTheSameNamespaces()
    {
        var extract = Read("n.cc", "namespace a { namespace b { void f(); } }\nnamespace a::b { void g(); }\n");

        Assert.Equal(["cpp:a", "cpp:a.b", "cpp:a.b.f()", "cpp:a.b.g()"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal("cpp:a", Node(extract, "cpp:a.b").Parent);
        Assert.Equal((1, 2), (Node(extract, "cpp:a").Start, Node(extract, "cpp:a").End));
    }

    /// <summary>
    /// Each namespace <c>namespace a::b::c</c> writes is headed by the declaration as written, and the header is made once: every
    /// part holds the very text, so a namespace written at any depth costs what each part adds to it, here and in the record,
    /// where a part's header is written against its holder's very text (<see cref="StoredName"/>).
    /// </summary>
    [Fact]
    public void ThePartsOfANestedNamespaceWrittenAtOnce_HoldOneHeaderText()
    {
        var extract = Read("n.cc", "namespace app::lib::detail { void f(); }\n");
        var parts = new[] { "cpp:app", "cpp:app.lib", "cpp:app.lib.detail" }.Select(id => Node(extract, id)).ToList();

        Assert.Equal(["namespace app::lib::detail", "namespace app::lib::detail", "namespace app::lib::detail"], parts.Select(part => part.Signature));
        Assert.Same(parts[0].Signature, parts[1].Signature);
        Assert.Same(parts[0].Signature, parts[2].Signature);

        // In the record the holder's header is the base of each part's, kept whole.
        Assert.Equal(new StoredName(string.Empty, "namespace app::lib::detail".Length), StoredName.Against(parts[1].Signature, [("signature", parts[0].Signature)]));
    }

    /// <summary>
    /// A declaration's later declarators, and each after a body, are headed by the declaration's type and their own part: the type is
    /// one text every one of them holds, each own part its own, and nothing is joined until a header is read; a header written whole
    /// and one held in parts are equal as their texts are. The record writes the type once and each part, and reads back the type
    /// shared again. So many names of a long type cost the type once, in memory and in the record.
    /// </summary>
    [Fact]
    public void LaterDeclaratorsHoldTheTypeOnce_AndAreJoinedOnlyWhenRead()
    {
        var extract = Read("d.cc", "unsigned long long int first, second, third;\nstruct S { int x; } s, t;\n");
        var first = Node(extract, "cpp:first");
        var second = Node(extract, "cpp:second");
        var third = Node(extract, "cpp:third");

        // The first declarator's header is the declaration as written; each other's is the type, held once, and its own part.
        Assert.Null(first.Signed!.Head);
        Assert.Equal("unsigned long long int first", first.Signed.Own);
        Assert.Equal("unsigned long long int", second.Signed!.Head);
        Assert.Same(second.Signed.Head, third.Signed!.Head);
        Assert.Equal(["second", "third"], new[] { second.Signed.Own, third.Signed!.Own });
        Assert.False(second.Signed.Joined);

        // Joined when read, once.
        Assert.Equal("unsigned long long int second", second.Signature);
        Assert.True(second.Signed.Joined);
        Assert.Same(second.Signature, second.Signature);
        Assert.Equal(second, second with { Signature = "unsigned long long int second" });

        var s = Node(extract, "cpp:s");
        var t = Node(extract, "cpp:t");

        // Each declarator after a body is headed by the type as the declaration writes it before the body.
        Assert.Equal("struct S", s.Signed!.Head);
        Assert.Same(s.Signed.Head, t.Signed!.Head);
        Assert.Equal(["struct S s", "struct S t"], new[] { s.Signature, t.Signature });

        // The record: the type once, each part its own; read back, the type is shared again and each header reads as before.
        var text = JsonSerializer.Serialize(extract, JsonStateFile.LineOptions);

        Assert.Equal(1, text.Split("\"signatureHead\":\"unsigned long long int\"").Length - 1);
        Assert.Equal(1, text.Split("\"signatureHead\":\"struct S\"").Length - 1);
        Assert.Contains("\"signature\":\"second\"", text, StringComparison.Ordinal);
        Assert.Contains("\"signature\":\"third\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("unsigned long long int second", text, StringComparison.Ordinal);

        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!;

        Assert.Equal(text, JsonSerializer.Serialize(back, JsonStateFile.LineOptions));
        Assert.Same(Node(back, "cpp:second").Signed!.Head, Node(back, "cpp:third").Signed!.Head);
        Assert.Same(Node(back, "cpp:s").Signed!.Head, Node(back, "cpp:t").Signed!.Head);
        Assert.Equal(["unsigned long long int second", "struct S t"], new[] { Node(back, "cpp:second").Signature, Node(back, "cpp:t").Signature });
    }

    /// <summary>What a header's anonymous namespace declares is each includer's: the repository's, as its macros are.</summary>
    [Fact]
    public void AHeadersAnonymousNamespace_IsTheRepositorys()
    {
        var extract = Read("h.hpp", "namespace { int helper(); }\nstatic int count;\n");

        Assert.Equal(["cpp:count", "cpp:helper()"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(extract.Scopes, scope => !scope.Open);
    }

    /// <summary>
    /// A macro standing in the place of a declaration - at a namespace's scope, or alone on its line in a class - is marked and
    /// declares nothing; one given arguments is a node of its own, the file's alone, a test where the link finds its macro's
    /// text writes one (<see cref="ExtractNode.TestByMacro"/>).
    /// </summary>
    [Fact]
    public void AMacroInThePlaceOfADeclaration_IsMarked_AndDeclaresNothing()
    {
        var extract = Read("m.hpp", """
            namespace app {
            DECLARE_MODULE(io);
            class Widget {
                Q_OBJECT
            public:
                void show();
            };
            }
            """);

        Assert.Equal(
            [(2, "the macro DECLARE_MODULE stands here in the place of a declaration, which is not expanded: a test where its text writes one"), (4, "the macro Q_OBJECT stands here in the place of a declaration, which is not seen")],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)));
        Assert.Equal(Enumerable.Repeat(CFamilyReading.UnexpandedMacro, 2), extract.Dynamic.Select(dynamic => dynamic.Kind));
        CodeGraphContract.Signed(new CppExtractor(), extract, "m.hpp");
        Assert.Equal(["cpp:app", "cpp:app.Widget", "cpp:app.Widget.show()", "cpp:m.hpp:app.DECLARE_MODULE(io)"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(["cpp:m.hpp:app.DECLARE_MODULE(io)"], extract.Nodes.Where(node => node.TestByMacro).Select(node => node.Id.Whole()));
    }

    /// <summary>A literal inside a parameter's type's arguments is the type's: such a function is no variable its type makes.</summary>
    [Fact]
    public void ALiteralInATypesArguments_MakesNoVariable()
    {
        var extract = Read("a.hpp", "class V {\n    void set(std::array<int, 4> a);\n    Vec<3> add(Vec<3> o) const;\n    void fill(char buf[16]);\n    void half(std::array<int, N / 2> a);\n    void pick(std::enable_if_t<N == 2, int> a);\n};\nstd::bitset<8> mask(std::bitset<8> m);\n");

        Assert.Equal(
            [("cpp:V.add(Vec<3>)const", "method"), ("cpp:V.fill(char[16])", "method"), ("cpp:V.half(std::array<int,N/2>)", "method"), ("cpp:V.pick(std::enable_if_t<N==2,int>)", "method"), ("cpp:V.set(std::array<int,4>)", "method"), ("cpp:mask(std::bitset<8>)", "function")],
            extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => (node.Id.Whole(), node.SubKind)).Order());
    }

    /// <summary>A member template's body, read once its class's is, is read with the template's parameters: a value of one of them is of no type the repository declares.</summary>
    [Fact]
    public void AMemberTemplatesBody_IsReadWithItsParameters()
    {
        var extract = Read("c.hpp", "class C {\n    template <class U> void conv(U u) { U y = u; y.go(); }\n};\n");

        var go = Assert.Single(extract.References, reference => reference.Name == "go");
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Value), go.Qualifier);
    }

    /// <summary>A lambda a statement's word comes before, and an array <c>new</c> makes, call no element.</summary>
    [Fact]
    public void ALambdaAndAnArraysNew_CallNoElement()
    {
        var extract = Read("l.cc", "auto f() { return [this](int x) { return x; }; }\nvoid g(int n) { auto p = new Foo[n](); auto q = new int[n](); }\n");

        Assert.Empty(extract.Dynamic);
        Assert.Contains(extract.References, reference => reference is { Kind: CodeEdgeKinds.Instantiates, Name: "Foo" });
    }

    /// <summary>What an array's bounds and a placement's arguments call, a <c>new</c> writes, is called.</summary>
    [Fact]
    public void WhatANewsBoundsAndPlacementCall_IsCalled()
    {
        var extract = Read("n.cc", """
            void g(Pool& pool, Dir dir, Vec v, const char* s, int n) {
                char* b = new char[strlen(s) + 1];
                auto items = new Item[count_items(dir)];
                auto t = new (pool.get(n)) T;
                auto w = new int[v.size()]();
            }
            """);

        Assert.Empty(extract.Dynamic);
        Assert.Equal(
            [("count_items", null), ("get", "Pool"), ("size", "Vec"), ("strlen", null)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Qualifier?.Name)).Order());
    }

    /// <summary>
    /// A condition's comparisons declare no variable - a variable there is given its value - and neither does what follows
    /// a conditional's colon: each name keeps the type its parameter gives it, and a function pointer stays one.
    /// </summary>
    [Fact]
    public void AConditionsComparisons_AndAConditionalsValues_DeclareNoVariable()
    {
        var extract = Read("c.cc", """
            void (*cb)(int);
            void f(Node* parent, Node* child, Node* p, Node* n, int rows, int cols, int total, int a, bool c, Engine* e) {
                if (parent && child) { child->attach(parent); }
                if (p && n == 0) n->drop();
                if (rows * cols == total) cols++;
                while (a && cb(a)) {}
                int x = c ? 1 : a * e;
                e->start();
            }
            """);

        Assert.Equal(
            [("attach", "Node"), ("drop", "Node"), ("start", "Engine")],
            extract.References.Where(reference => reference.Name is "attach" or "drop" or "start").Select(reference => (reference.Name, reference.Qualifier?.Name)).Order());
        Assert.Contains(extract.Dynamic, dynamic => dynamic.Why == "a call through the function pointer cb");
    }

    /// <summary>
    /// In code a condition's comparisons and logic are no type's arguments - <c>i &lt; 0 || i &gt; (int)n</c> and
    /// <c>i &lt; n &amp;&amp; a[i] &gt; f(x)</c> call no <c>i</c> and declare nothing - while its arithmetic, an address
    /// and a pointer's or a reference's mark may be, as a declaration's comparisons may.
    /// </summary>
    [Fact]
    public void AConditionsComparisons_AreNoTypesArguments_InCode()
    {
        var extract = Read("k.cc", """
            void check(int idx, int n, int j, Node* m, int lo, int hi, int* a) {
                if (idx < 0 || idx > (int)n) { fail(); }
                for (; idx < n || j > m; idx++) m->go();
                if (lo < hi && n > (hi - lo)) { g(); }
                while (lo < hi && (*a) > (hi - lo)) lo++;
                for (int i = 0; i < n && a[i] > f(x); ++i) { }
                for (; idx < n && j > m; idx++) m->stop();
                auto last = std::get<N - 1>(t);
                auto w = std::make_unique<Widget*>(x);
                auto v = std::forward<T&&>(t);
                process<N * 2>(x);
                Grid<2 * N> grid(arg);
                sink.connect<&Listener::receive>(listener);
                std::function<Widget*(int)> make = factory;
                make(3);
            }
            """);

        Assert.Equal(
            [("connect", "sink"), ("f", null), ("fail", null), ("forward", "std"), ("g", null), ("get", "std"), ("go", "Node"), ("make_unique", "std"), ("process", null), ("stop", "Node")],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Qualifier?.Name)).Order());
        Assert.Equal(["Grid"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Instantiates).Select(reference => reference.Name));
        Assert.Equal(["a call through the function pointer make"], extract.Dynamic.Select(dynamic => dynamic.Why));
    }

    /// <summary>The types a type's arguments name are referenced too, a template's own parameters and the standard library's left out.</summary>
    [Fact]
    public void ATypesArguments_AreReferenced()
    {
        var extract = Read("t.hpp", "struct Tree {\n    std::vector<Widget*> kids_;\n    std::map<Key, std::vector<app::Val>> index_;\n};\n");

        Assert.Equal(
            [("Key", null), ("Val", "app"), ("Widget", null)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.References).Select(reference => (reference.Name, reference.Qualifier?.Name)).Order());
    }

    /// <summary>A variable a condition declares - a for's, an if's (an if constexpr's too), a catch's, a range-for's - is of the type it is declared with.</summary>
    [Fact]
    public void AVariableAConditionDeclares_IsOfItsType()
    {
        var extract = Read("c.cc", """
            void f() {
                for (Engine* e = first(); e; e = next(e)) e->start();
                if (Engine* g = find()) g->stop();
                if constexpr (Pump* q = pump()) q->prime();
                try { run(); } catch (const Error& err) { err.report(); }
                for (Wheel* w : wheels) w->spin();
            }
            """);

        Assert.Equal(
            [("prime", "type", "Pump"), ("report", "type", "Error"), ("spin", "type", "Wheel"), ("start", "type", "Engine"), ("stop", "type", "Engine")],
            extract.References.Where(reference => reference.Name is "start" or "stop" or "report" or "spin" or "prime").Select(reference => (reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name)).Order());
    }

    /// <summary>A value an operator joins is no variable declared: <c>a * b</c> leaves what <c>b</c> is as its parameter says.</summary>
    [Fact]
    public void AProduct_DeclaresNoVariable()
    {
        var extract = Read("p.cc", "void f(Foo a, Bar b) {\n    auto z = a * b;\n    x = a && b;\n    b.run();\n}\n");

        var run = Assert.Single(extract.References, reference => reference.Name == "run");
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Type, "Bar"), run.Qualifier);
    }

    /// <summary>
    /// Namespaces nested five thousand blocks deep are read whole from a stack of a megabyte - each block's declarations
    /// walked on the reader's stack of walks (<see cref="ScanStack"/>), never by a call a block - marking nothing dynamic:
    /// the type at the bottom, its member and what the member's body calls, read once the type's members are, and the
    /// declarations after them.
    /// </summary>
    [Fact]
    public async Task ABlockFiveThousandDeep_IsReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, $"cpp:Deep cpp:Deep.run() cpp:after()\ncpp:Deep.run() {CodeEdgeKinds.Calls} go 1", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(BlockFiveThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ABlockFiveThousandDeep_IsReadWhole"/>: the ids of the nodes read, in order, then the references.</summary>
    internal static string BlockFiveThousandDeep() => SmallStack.Run(() =>
    {
        var text = string.Concat(Enumerable.Repeat("namespace { ", 5_000)) + "struct Deep { void run() { go(); } }; " + new string('}', 5_000) + "\nvoid after();\n";
        var extract = Read("deep.hpp", text);

        Assert.Empty(extract.Dynamic);
        return $"{string.Join(' ', extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal))}\n{Runs(extract)}";
    });

    /// <summary>
    /// Placements of a <c>new</c> nested five thousand deep are read whole from a stack of a megabyte, each placement's
    /// code a reading of its own on the reader's stack of them: the innermost's call first, then each <c>new</c>'s type
    /// from the inside out, and the code after them.
    /// </summary>
    [Fact]
    public async Task PlacementsNestedFiveThousandDeep_AreReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, $"cpp:after() cpp:f()\ncpp:f() {CodeEdgeKinds.Calls} arena 2\ncpp:f() {CodeEdgeKinds.Instantiates} T 2 (5000 times)\ncpp:after() {CodeEdgeKinds.Calls} done 4", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(PlacementsNestedFiveThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="PlacementsNestedFiveThousandDeep_AreReadWhole"/>: the ids of the nodes read, in order, then the references.</summary>
    internal static string PlacementsNestedFiveThousandDeep() => SmallStack.Run(() =>
    {
        var placed = string.Concat(Enumerable.Repeat("new (", 5_000)) + "arena()" + string.Concat(Enumerable.Repeat(") T", 5_000));
        var extract = Read("p.cc", $"void f() {{\n    auto p = {placed};\n}}\nvoid after() {{ done(); }}\n");

        Assert.Empty(extract.Dynamic);
        return $"{string.Join(' ', extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal))}\n{Runs(extract)}";
    });

    /// <summary>
    /// A type whose template's arguments nest a hundred thousand deep is read whole from a stack of a megabyte - each list
    /// of arguments, and each type among them, a reading of its own on the reader's stack of them - its references each
    /// template's from the outside in and the innermost type's last.
    /// </summary>
    [Fact]
    public async Task ATemplateTypeAHundredThousandArgumentsDeep_IsReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, $"cpp:Tree.kids {CodeEdgeKinds.References} Box 2 (100000 times)\ncpp:Tree.kids {CodeEdgeKinds.References} Widget 2", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(TemplateTypeAHundredThousandArgumentsDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ATemplateTypeAHundredThousandArgumentsDeep_IsReadWhole"/>: the references read.</summary>
    internal static string TemplateTypeAHundredThousandArgumentsDeep() => SmallStack.Run(() =>
    {
        var type = string.Concat(Enumerable.Repeat("Box<", 100_000)) + "Widget" + new string('>', 100_000);
        var extract = Read("t.hpp", $"struct Tree {{\n    {type} kids;\n}};\n");

        Assert.Empty(extract.Dynamic);
        Assert.Equal("Box", Node(extract, "cpp:Tree.kids").ValueType);
        return Runs(extract);
    });

    /// <summary>
    /// A smart pointer's held type nested a hundred thousand deep is what a value of it is, read from a stack of a megabyte:
    /// each pointer's held type read on in a loop to the innermost, which qualifies a call through the value; the
    /// standard library's templates are referenced by none of their names.
    /// </summary>
    [Fact]
    public async Task ASmartPointerAHundredThousandDeep_QualifiesACall_ByTheTypeItHolds()
    {
        Assert.Equal(
            new ChildRunAnswer(0, $"cpp:f() {CodeEdgeKinds.References} Engine 2\ncpp:f() {CodeEdgeKinds.Calls} start 3 type Engine", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(SmartPointerAHundredThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ASmartPointerAHundredThousandDeep_QualifiesACall_ByTheTypeItHolds"/>: the references read.</summary>
    internal static string SmartPointerAHundredThousandDeep() => SmallStack.Run(() =>
    {
        var type = string.Concat(Enumerable.Repeat("std::unique_ptr<", 100_000)) + "Engine" + new string('>', 100_000);
        var extract = Read("f.cc", $"void f() {{\n    {type} p;\n    p->start();\n}}\n");

        Assert.Empty(extract.Dynamic);
        return Runs(extract);
    });

    /// <summary>
    /// A head written under each branch of a conditional over one body is read by its first head, and the body holds what
    /// every branch writes after its own head - the first branch's members, enumerators, declarations and calls among
    /// them - the head another branch repeats none of it: a class, an enumeration, a namespace and a linkage block each
    /// one node holding its members - never a nested one of its own name - and a function calls what its first head's
    /// defaults call, and nothing another head names.
    /// </summary>
    [Fact]
    public void AHeadUnderEachBranch_IsReadByItsFirst_TheOthersNoneOfItsBody()
    {
        var extract = Read("s.hpp", """
            #ifdef _WIN32
            class Sock : public A, public B {
                SOCKET h_;
            #else
            class Sock : public A {
                int fd_;
            #endif
                void send();
            };
            #if WIDE
            enum class Mode : long {
                Wide,
            #else
            enum class Mode {
            #endif
                On,
            };
            #ifdef V2
            namespace net {
            void wide();
            #else
            namespace net {
            #endif
            void open();
            }
            #ifdef C_API
            extern "C" {
            void api();
            #else
            extern "C" {
            #endif
            void closed();
            }
            #ifdef FAST
            void run(int a = fast()) {
                quick();
            #else
            void run(int a = slow()) {
            #endif
                go();
            }
            """);

        Assert.Equal(
            [
                "cpp:Mode", "cpp:Mode.On", "cpp:Mode.Wide", "cpp:Sock", "cpp:Sock.fd_", "cpp:Sock.h_", "cpp:Sock.send()", "cpp:api()", "cpp:closed()", "cpp:net",
                "cpp:net.open()", "cpp:net.wide()", "cpp:run(int)",
            ],
            extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(["A", "B"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Inherits).Select(reference => reference.Name));
        Assert.Equal(["fast", "quick", "go"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name));
    }

    /// <summary>
    /// A type's keyword before two names and a brace declares a variable of the type the first names, the brace its
    /// initializer, where the brace is one: after <c>struct</c> or <c>union</c> holding no <c>;</c> at its top -
    /// <c>struct sockaddr_in addr_{};</c>, <c>struct timeval tv_{1, 2};</c> - and after an enumeration holding nothing. A
    /// brace holding a member's <c>;</c>, one after <c>class</c> - <c>class DllExport Empty {};</c> too - and one after
    /// names each written as a macro is open the body of the last name's type, an export macro before it.
    /// </summary>
    [Fact]
    public void ABraceInitialisedVariableOfATaggedType_IsAVariable_ButABodyAfterAnExportMacro()
    {
        var extract = Read("n.hpp", """
            class Outer {
                struct sockaddr_in addr_{};
                struct timeval tv_{1, 2};
                int n_;
            };
            namespace net { struct sockaddr_in any_{}; }
            enum Color shade_{};
            class API_EXPORT Widget { int w_; };
            class DllExport Gadget { void f(); };
            struct DllExport Part { int p; };
            class DllExport Empty {};
            """);

        Assert.Equal(
            [
                ("cpp:Empty", "class"), ("cpp:Gadget", "class"), ("cpp:Gadget.f()", "method"), ("cpp:Outer", "class"), ("cpp:Outer.addr_", "field"),
                ("cpp:Outer.n_", "field"), ("cpp:Outer.tv_", "field"), ("cpp:Part", "struct"), ("cpp:Part.p", "field"), ("cpp:Widget", "class"),
                ("cpp:Widget.w_", "field"), ("cpp:net", null), ("cpp:net.any_", "variable"), ("cpp:shade_", "variable"),
            ],
            extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind)));
        Assert.Equal(
            ("sockaddr_in", "timeval", "sockaddr_in", "Color"),
            (Node(extract, "cpp:Outer.addr_").ValueType, Node(extract, "cpp:Outer.tv_").ValueType, Node(extract, "cpp:net.any_").ValueType, Node(extract, "cpp:shade_").ValueType));
    }

    /// <summary>
    /// A brace holding at its top what a member list holds and no initialiser does - a function's body, its parameters'
    /// <c>)</c> and the words after them before it, or an access label - opens a type's body, an export macro before its
    /// name, whatever else it holds; and so does one whose head each branch of a conditional repeats, the first branch
    /// writing nothing after its own. A lambda's body is a value, and the brace that holds one an initialiser.
    /// </summary>
    [Fact]
    public void ABraceHoldingAFunctionsBodyOrAnAccessLabel_IsATypesBody()
    {
        var extract = Read("b.hpp", """
            struct DllExport Less { bool operator()(int a, int b) const { return a < b; } };
            struct DllExport Widget { Widget() {} };
            struct DllExport Open { public: };
            #ifdef WIDE
            struct DllExport Pair {
            #else
            struct DllExport Pair {
            #endif
                int a;
            };
            struct Callback cb_{[](int a) { return a; }};
            """);

        Assert.Equal(
            [
                ("cpp:Less", "struct"), ("cpp:Less.operator()(int,int)const", "operator"), ("cpp:Open", "struct"), ("cpp:Pair", "struct"), ("cpp:Pair.a", "field"),
                ("cpp:Widget", "struct"), ("cpp:Widget.Widget()", "constructor"), ("cpp:cb_", "variable"),
            ],
            extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind!)));
    }

    /// <summary>
    /// A bit-field of an enumeration's type - <c>enum Color c : 4;</c> - is a field of that type: after two names a base
    /// list or a final defines the last only where a body follows, as an export macro's does (<c>enum DllExport E : int {</c>,
    /// <c>class DllExport Sealed final {</c>).
    /// </summary>
    [Fact]
    public void AnEnumerationsBitField_IsAField_ButABaseListBeforeABodyDefines()
    {
        var extract = Read("f.hpp", """
            struct S { enum Color c : 4; unsigned d : 2; };
            enum DllExport E : int { A };
            class DllExport Sealed final { int s; };
            """);

        Assert.Equal(
            [("cpp:A", "enumerator"), ("cpp:E", "enum"), ("cpp:S", "struct"), ("cpp:S.c", "field"), ("cpp:S.d", "field"), ("cpp:Sealed", "class"), ("cpp:Sealed.s", "field")],
            extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind!)));
        Assert.Equal("Color", Node(extract, "cpp:S.c").ValueType);
        Assert.Contains(extract.References, reference => reference is { Kind: CodeEdgeKinds.References, Name: "Color" } && reference.From.Is("cpp:S.c"));
    }

    /// <summary>
    /// A raw string's value is what its parentheses hold as written, its delimiter and its prefix none of it, and a
    /// user-defined literal's suffix is no name the code reads; a parameter's default is its function's code; a structured
    /// binding's names are its own variables, a type a declaration is written with is a reference and no use, a scope a
    /// <c>::</c> follows no use, and a conditional's branch is one.
    /// </summary>
    [Fact]
    public void ARawStringIsAsWritten_ASuffixAndABindingAndAScopeAreNoUses_ADefaultIsItsFunctions()
    {
        var extract = Read("src/t.cpp", """
            #include <map>

            namespace shapes
            {
            enum class Kind { One, Two };

            void log(const char *name = "parameter default", int n = LIMIT);

            int take(std::map<int, int> &m, bool c)
            {
                auto raw = R"x(not ) a "call(" here)x";
                auto pattern = R"(\d+)";
                auto wide = LR"(C:\temp)";
                auto text = "abc"s;
                Kind which = Kind::One;
                for (auto& [key, value] : m) { use(key, value); }
                return c ? COUNT : 0;
            }
            }
            """);

        const string Log = "cpp:shapes.log(const char*,int)";
        const string Take = "cpp:shapes.take(std::map<int,int>&,bool)";

        Assert.Equal(
            [
                new LiteralRow("parameter default", 7, Log),
                new LiteralRow("not ) a \"call(\" here", 11, Take),
                new LiteralRow("\\d+", 12, Take),
                new LiteralRow("C:\\temp", 13, Take),
                new LiteralRow("abc", 14, Take),
            ],
            LiteralRow.Of(extract));
        Assert.Equal(
            [(Log, CodeEdgeKinds.Uses, "LIMIT", 7), (Take, CodeEdgeKinds.References, "Kind", 15), (Take, CodeEdgeKinds.Uses, "One", 15), (Take, CodeEdgeKinds.Calls, "use", 16), (Take, CodeEdgeKinds.Uses, "COUNT", 17)],
            extract.References.Select(reference => (reference.From.Whole(), reference.Kind, reference.Name, reference.Line)));
    }

    /// <summary>
    /// A call's receiver is read by every name it writes, however many: a chain of two names or more is written as links
    /// (<see cref="ExtractQualifier.Link"/>), each name's reference linking its qualifier to the reference of the name before
    /// it, so a chain of sixty names is sixty references of one name each, and the call's qualifier reads them all.
    /// </summary>
    [Fact]
    public void AReceiverOfSixtyNames_IsReadByThemAll_AsLinks()
    {
        var names = Enumerable.Range(0, 60).Select(at => $"n{at}").ToList();
        var extract = Read("src/t.cpp", $"void run()\n{{\n    {string.Join('.', names)}.go();\n}}\n");

        Assert.Equal(
            [
                (CodeEdgeKinds.Uses, "n0", null, (QualifiedName?)null, null), (CodeEdgeKinds.Uses, "n1", CodeQualifierKinds.Value, (QualifiedName?)"n0", null),
                .. names.Skip(2).Select((name, at) => (CodeEdgeKinds.Uses, name, (string?)CodeQualifierKinds.Value, (QualifiedName?)null, (int?)(at + 1))),
                (CodeEdgeKinds.Calls, "go", CodeQualifierKinds.Value, (QualifiedName?)null, 59),
            ],
            extract.References.Select(reference => (reference.Kind, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name, reference.Qualifier?.Link)));
        Assert.Equal(string.Join('.', names), extract.Written(extract.References[^1].Qualifier));
        Assert.Equal("n0.n1.n2", extract.Written(extract.References[3].Qualifier));
    }

    /// <summary>
    /// A chain of scopes is read by every name it writes, however many: each scope written between two <c>::</c> is a use
    /// of its own - a template's name before its arguments too - and what follows a <c>::</c> is qualified by a link to it
    /// (<see cref="ExtractQualifier.Link"/>), the chain's first scope by its one name; so sixty scopes are sixty references
    /// of one name each, and the call's qualifier reads them all.
    /// </summary>
    [Fact]
    public void AChainOfSixtyScopes_IsReadByThemAll_AsLinks()
    {
        var names = Enumerable.Range(0, 60).Select(at => $"n{at}").ToList();
        var extract = Read("src/t.cpp", $"void run()\n{{\n    {string.Join("::", names)}::Box<int>::go();\n}}\n");

        Assert.Equal(
            [
                .. names.Skip(1).Select((name, at) => (CodeEdgeKinds.Uses, name, (string?)CodeQualifierKinds.Type, at == 0 ? (QualifiedName?)"n0" : null, at == 0 ? null : (int?)(at - 1))),
                (CodeEdgeKinds.Uses, "Box", CodeQualifierKinds.Type, (QualifiedName?)null, 58),
                (CodeEdgeKinds.Calls, "go", CodeQualifierKinds.Type, (QualifiedName?)null, 59),
            ],
            extract.References.Select(reference => (reference.Kind, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name, reference.Qualifier?.Link)));
        Assert.Equal($"{string.Join('.', names)}.Box", extract.Written(extract.References[^1].Qualifier));
        Assert.Equal("n0.n1.n2", extract.Written(extract.References[2].Qualifier));
    }

    /// <summary>
    /// A type C++ writes in a body is a reference and no use - a declaration's with its pointer's, reference's and
    /// template's marks, a lambda's, a catch's and a range-for's parameter's, a cast's, a named cast's, a call's type
    /// arguments, a scope's - and a type a brace initializes is made; a template's argument that is a value - a macro's
    /// arithmetic, a member's address - is read as code, its names uses.
    /// </summary>
    [Fact]
    public void ATypeABodyWrites_IsAReference_AndATemplatesValueArgumentCode()
    {
        var extract = Read("src/t.cpp", """
            #define LIMIT 4

            void take(void *p)
            {
                std::vector<VecModel> v;
                const RefModel& r = make();
                std::unique_ptr<UniqModel> u;
                auto a = static_cast<CastModel*>(p);
                auto s = std::make_shared<MadeModel>();
                auto l = [](LambdaModel& m) { return m; };
                auto b = (OldModel *)p;
                std::array<int, LIMIT / 2> arr;
                connect<&Listener::receive>(p);
                auto q = Point{1, 2};
                for (const Entry& e : entries) { }
                try { } catch (const Failure& error) { }
                Box<Inner>::make();
            }
            """);

        Assert.Equal(
            [
                (CodeEdgeKinds.References, "VecModel", "", 5), (CodeEdgeKinds.References, "RefModel", "", 6), (CodeEdgeKinds.Calls, "make", "", 6),
                (CodeEdgeKinds.References, "UniqModel", "", 7), (CodeEdgeKinds.References, "CastModel", "", 8), (CodeEdgeKinds.Calls, "make_shared", "type std", 9),
                (CodeEdgeKinds.References, "MadeModel", "", 9), (CodeEdgeKinds.References, "LambdaModel", "", 10), (CodeEdgeKinds.References, "OldModel", "", 11),
                (CodeEdgeKinds.Uses, "LIMIT", "", 12), (CodeEdgeKinds.Calls, "connect", "", 13), (CodeEdgeKinds.Uses, "receive", "type Listener", 13),
                (CodeEdgeKinds.Instantiates, "Point", "", 14), (CodeEdgeKinds.References, "Entry", "", 15), (CodeEdgeKinds.Uses, "entries", "", 15),
                (CodeEdgeKinds.References, "Failure", "", 16), (CodeEdgeKinds.References, "Inner", "", 17), (CodeEdgeKinds.Calls, "make", "type Box", 17),
            ],
            extract.References.Select(reference => (reference.Kind, reference.Name, $"{reference.Qualifier?.Kind} {reference.Qualifier?.Name}".Trim(), reference.Line)));
    }

    /// <summary>
    /// An enumerator's value is its enumerator's code - a scoped enumeration's too - what it reads a use: the enumerators
    /// before it, and a member of another type by its scope.
    /// </summary>
    [Fact]
    public void AnEnumeratorsValue_IsTheEnumeratorsCode()
    {
        var extract = Read("src/t.cpp", """
            enum class Flags { Read = 1, Write = 2, All = Read | Write, Max = Limits::top };
            """);

        Assert.Equal(
            [("cpp:Flags.All", "Read", ""), ("cpp:Flags.All", "Write", ""), ("cpp:Flags.Max", "top", "type Limits")],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.From.Whole(), reference.Name, $"{reference.Qualifier?.Kind} {reference.Qualifier?.Name}".Trim())));
    }

    private static FileExtract Read(string path, string text) => new CppExtractor().Extract(new CodeFileInput(path, text));

    private static ExtractNode Node(FileExtract extract, string id) => Assert.Single(extract.Nodes, node => node.Id == id);

    /// <summary>
    /// The references of <paramref name="extract"/>, a line each - its node, kind, name, line and qualifier, a chain its
    /// qualifier writes as links read whole - in order, each run of lines alike written once with how many it is.
    /// </summary>
    private static string Runs(FileExtract extract)
    {
        var runs = new List<(string Line, int Count)>();

        foreach (var reference in extract.References)
        {
            var line = $"{reference.From} {reference.Kind} {reference.Name} {reference.Line} {reference.Qualifier?.Kind} {extract.Written(reference.Qualifier)}".TrimEnd();

            if (runs.Count > 0 && runs[^1].Line == line)
            {
                runs[^1] = (line, runs[^1].Count + 1);
            }
            else
            {
                runs.Add((line, 1));
            }
        }

        return string.Join('\n', runs.Select(run => run.Count > 1 ? $"{run.Line} ({run.Count} times)" : run.Line));
    }

    /// <summary>Two imports alike in every field, their filters by their names.</summary>
    private sealed class ImportComparer : IEqualityComparer<ExtractImport>
    {
        public static ImportComparer Instance { get; } = new();

        public bool Equals(ExtractImport? x, ExtractImport? y)
            => x is not null && y is not null && x with { Show = null, Hide = null } == y with { Show = null, Hide = null }
                && (x.Show ?? []).SequenceEqual(y.Show ?? []) && (x.Hide ?? []).SequenceEqual(y.Hide ?? []);

        public int GetHashCode(ExtractImport obj) => obj.Target.GetHashCode(StringComparison.Ordinal);
    }

    private const string Reads = """
        namespace reads {

        const char *const greeting = "hello world";

        struct Table {
            static constexpr int count = 0;
        };

        enum class Kind { One, Two = One + 1 };

        int take(int local)
        {
            int own = 4;
            Table::count += local + own;
            Kind which = Kind::One;
            return greeting == " padding " ? Table::count : 0;
        }

        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("src/reads.cpp", Reads)
        {
            Edges =
            [
                // An enumerator's value read by its enumerator, a static read through its struct, a local's type a
                // reference, and an enum member read through its enum.
                new("cpp:reads.Kind.Two", "cpp:reads.Kind.One", CodeEdgeKinds.Uses, 9, CodeConfidences.Exact),
                new("cpp:reads.take(int)", "cpp:reads.Table.count", CodeEdgeKinds.Uses, 14, CodeConfidences.Exact),
                new("cpp:reads.take(int)", "cpp:reads.Kind", CodeEdgeKinds.References, 15, CodeConfidences.Exact),
                new("cpp:reads.take(int)", "cpp:reads.Kind.One", CodeEdgeKinds.Uses, 15, CodeConfidences.Exact),
                new("cpp:reads.take(int)", "cpp:reads.greeting", CodeEdgeKinds.Uses, 16, CodeConfidences.Exact),
            ],
        },
        new("include/shapes/shape.hpp", ShapeHeader)
        {
            Nodes =
            [
                new("cpp:shapes", CodeNodeKinds.Namespace, (5, 32)),
                new("cpp:shapes.Shape", CodeNodeKinds.Type, (8, 21)),
                new("cpp:shapes.Shape.Shape(std::string)", CodeNodeKinds.Member, (10, 10)),
                new("cpp:shapes.Shape.~Shape()", CodeNodeKinds.Member, (11, 11)),
                new("cpp:shapes.Shape.area()const", CodeNodeKinds.Member, (12, 12)),
                new("cpp:shapes.Shape.name()const", CodeNodeKinds.Member, (13, 13)),
                new("cpp:shapes.Shape.draw(Canvas&,int)", CodeNodeKinds.Member, (14, 14)),
                new("cpp:shapes.Shape.log(const std::string&)", CodeNodeKinds.Member, (17, 17)),
                new("cpp:shapes.Shape.name_", CodeNodeKinds.Member, (20, 20)),
                new("cpp:shapes.Circle", CodeNodeKinds.Type, (23, 30)),
                new("cpp:shapes.Circle.area()const", CodeNodeKinds.Member, (26, 26)),
            ],
            Edges =
            [
                new("cpp:shapes.Circle", "cpp:shapes.Shape", CodeEdgeKinds.Inherits, 23, CodeConfidences.Exact),
                new("cpp:shapes.Circle.area()const", "cpp:shapes.Shape.area()const", CodeEdgeKinds.Overrides, 26, CodeConfidences.Exact),
            ],
        },
        new("src/shape.cpp", Shape)
        {
            Nodes =
            [
                new("cpp:shapes.Shape.draw(Canvas&,int)", CodeNodeKinds.Member, (8, 13)),
                new("cpp:shapes.Circle.area()const", CodeNodeKinds.Member, (23, 23)),
            ],
            Edges =
            [
                new("file:src/shape.cpp", "file:include/shapes/shape.hpp", CodeEdgeKinds.Imports, 1, CodeConfidences.Unique),
                new("file:src/shape.cpp", "file:src/canvas.hh", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
                new("cpp:shapes.Shape.draw(Canvas&,int)", "cpp:shapes.Canvas.plot(int)", CodeEdgeKinds.Calls, 10, CodeConfidences.Exact),
                new("cpp:shapes.Shape.draw(Canvas&,int)", "cpp:shapes.Shape.log(const std::string&)", CodeEdgeKinds.Calls, 11, CodeConfidences.Exact),
                new("cpp:shapes.Shape.draw(Canvas&,int)", "cpp:shapes.Shape.name()const", CodeEdgeKinds.Calls, 11, CodeConfidences.Exact),
                new("cpp:shapes.Shape.draw(Canvas&,int)", "cpp:shapes.Shape.log(const std::string&)", CodeEdgeKinds.Calls, 12, CodeConfidences.Exact),
                new("cpp:shapes.Circle.area()const", "cpp:square(double)", CodeEdgeKinds.Calls, 23, CodeConfidences.Doubted),
            ],
        },
        new("src/canvas.hh", CanvasHeader)
        {
            Nodes =
            [
                new("cpp:shapes.Canvas", CodeNodeKinds.Type, (2, 6)),
                new("cpp:shapes.Canvas.plot(int)", CodeNodeKinds.Member, (4, 4)),
                new("cpp:shapes.Canvas.scaled(T)const", CodeNodeKinds.Member, (5, 5)),
            ],
        },
        new("src/canvas.cxx", Canvas)
        {
            Nodes =
            [
                new("cpp:shapes.Canvas.plot(int)", CodeNodeKinds.Member, (6, 15)),
            ],
            Edges =
            [
                new("cpp:shapes.Canvas.plot(int)", "cpp:shapes.Canvas", CodeEdgeKinds.Instantiates, 10, CodeConfidences.Exact),
                new("cpp:shapes.Canvas.plot(int)", "cpp:shapes.Canvas.plot(int)", CodeEdgeKinds.Calls, 11, CodeConfidences.Exact),
                new("cpp:shapes.Canvas.plot(int)", "cpp:shapes.Canvas.scaled(T)const", CodeEdgeKinds.Calls, 13, CodeConfidences.Exact),
            ],
        },
        new("src/math.cc", Math)
        {
            Nodes =
            [
                new("cpp:square(double)", CodeNodeKinds.Member, (3, 3)),
                new("cpp:src/math.cc:hidden(int)", CodeNodeKinds.Member, (6, 6)),
                new("cpp:src/math.cc:counter", CodeNodeKinds.Member, (9, 9)),
            ],
        },
        new("src/main.cpp", Main)
        {
            Nodes =
            [
                new("cpp:src/main.cpp:mode()", CodeNodeKinds.Member, (6, 6)),
                new("cpp:src/main.cpp:mode()~2", CodeNodeKinds.Member, (8, 8)),
                new("cpp:src/main.cpp:main(int,char**)", CodeNodeKinds.Member, (11, 18)),
                new("cpp:src/main.cpp:Shapes.Area", CodeNodeKinds.Member, (20, 20)),
            ],
            Edges =
            [
                new("cpp:src/main.cpp:main(int,char**)", "cpp:shapes.Circle", CodeEdgeKinds.Instantiates, 13, CodeConfidences.Unique),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:shapes.Shape.draw(Canvas&,int)", CodeEdgeKinds.Calls, 14, CodeConfidences.Exact),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:shapes.Canvas", CodeEdgeKinds.Instantiates, 14, CodeConfidences.Unique),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:shapes.Shape.area()const", CodeEdgeKinds.Calls, 16, CodeConfidences.Exact),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:legacy.answer()", CodeEdgeKinds.Calls, 17, CodeConfidences.Exact),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:shapes.detail.twice(T)", CodeEdgeKinds.Calls, 17, CodeConfidences.Exact),
                new("cpp:src/main.cpp:main(int,char**)", "cpp:clamp_to(int,int)", CodeEdgeKinds.Calls, 17, CodeConfidences.Doubted),
            ],
        },
        new("tests/shape_fixture.hpp", ShapeFixture),
        new("tests/shape_test.cc", ShapeTest)
        {
            Nodes =
            [
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", CodeNodeKinds.Member, (6, 10)),
            ],
            Edges =
            [
                // A test is a member of its fixture's, of what that is built on too, in whatever file they are; and it uses
                // what another file makes its cases with.
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", "cpp:shapes.ShapeTest", CodeEdgeKinds.Instantiates, 6, CodeConfidences.Exact),
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", "cpp:tests/shape_cases.cc:shapes.Small/ShapeTest.*", CodeEdgeKinds.Uses, 6, CodeConfidences.Exact),
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", "cpp:shapes.Traced.trace(int)", CodeEdgeKinds.Calls, 8, CodeConfidences.Exact),
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", "cpp:shapes.ShapeTest.corners()const", CodeEdgeKinds.Calls, 9, CodeConfidences.Exact),
            ],
        },
        new("tests/shape_cases.cc", ShapeCases)
        {
            Nodes =
            [
                new("cpp:tests/shape_cases.cc:shapes.Small/ShapeTest.*", CodeNodeKinds.Member, (7, 7)),
            ],
            Edges =
            [
                new("cpp:tests/shape_cases.cc:shapes.Small/ShapeTest.*", "cpp:shapes.sides(int)", CodeEdgeKinds.Calls, 7, CodeConfidences.Exact),
            ],
        },
        new("include/shapes/detail.ipp", Detail)
        {
            Nodes =
            [
                new("cpp:shapes.detail", CodeNodeKinds.Namespace, (1, 4)),
                new("cpp:shapes.detail.twice(T)", CodeNodeKinds.Member, (2, 3)),
            ],
        },
        new("include/shapes/inline.inl", Inline)
        {
            Nodes = [new("cpp:clamp_to(int,int)", CodeNodeKinds.Member, (1, 1))],
        },
        new("include/shapes/box.hxx", Box)
        {
            Nodes =
            [
                new("cpp:shapes.Box", CodeNodeKinds.Type, (2, 2)),
                new("cpp:shapes.Box.value", CodeNodeKinds.Member, (2, 2)),
                new("cpp:shapes.Box.Fill", CodeNodeKinds.Type, (2, 2)),
                new("cpp:shapes.Box.Fill.Empty", CodeNodeKinds.Member, (2, 2)),
            ],
        },
        new("include/shapes/legacy.h", Legacy)
        {
            Nodes = [new("cpp:legacy.answer()", CodeNodeKinds.Member, (1, 1))],
        },
    ];
}
