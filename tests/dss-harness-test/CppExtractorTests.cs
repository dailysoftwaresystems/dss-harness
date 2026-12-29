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

    /// <summary>What a constructor's initializers give its members and bases is its own code, as its body is.</summary>
    [Fact]
    public void AConstructorsInitializers_AreItsCode()
    {
        var extract = Read("a.cc", "A::A(int x) : Base(x), b_(make(\"made\")), c_{other(\"else\")} { body(\"last\"); }\n");

        Assert.Equal([new("made", 1, "cpp:A.A(int)"), new("else", 1, "cpp:A.A(int)"), new LiteralRow("last", 1, "cpp:A.A(int)")], LiteralRow.Of(extract));
        Assert.Equal("constructor", Node(extract, "cpp:A.A(int)").SubKind);
    }

    /// <summary>
    /// <c>using namespace</c> and <c>using enum</c> import a scope, <c>using X::y</c> the scope with its one name, a namespace
    /// alias the scope through its name, and <c>using N = T</c> is a type.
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

        Assert.Equal(["cpp:f()"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal(["x(1)", " ) \"y(2)\" ", "z(3)\nw(4)"], LiteralRow.Of(extract).Select(row => row.Value));
    }

    /// <summary>A class template's base list, its arguments and all, is passed over to its body, and the class is marked a template.</summary>
    [Fact]
    public void ABaseListOfATemplate_IsPassedOver()
    {
        var extract = Read("d.hpp", """
            template <class T, int N = 3>
            class D : public Base<int, std::vector<T>>, private ns::Other {
                T value;
                T get(T other) const;
            };
            """);

        Assert.Equal(["cpp:D", "cpp:D.get(T)const", "cpp:D.value"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Contains("template", Node(extract, "cpp:D").Modifiers);
    }

    /// <summary>A function with a trailing return type is read whole, its body the brace after the type, and the next declaration is its own.</summary>
    [Fact]
    public void ATrailingReturnType_EndsBeforeTheBody()
    {
        var extract = Read("t.cc", "auto f() -> int { return g(\"g\"); }\nint h() { return k(\"k\"); }\nauto m() -> std::string { return n(\"n\"); }\n");

        Assert.Equal([new("g", 1, "cpp:f()"), new("k", 2, "cpp:h()"), new LiteralRow("n", 3, "cpp:m()")], LiteralRow.Of(extract));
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

    /// <summary>
    /// Namespaces nested five thousand blocks deep are read whole from a stack of a megabyte - each block's declarations
    /// walked on the reader's stack of walks (<see cref="ScanStack"/>), never by a call a block - marking nothing dynamic:
    /// the type at the bottom, its member and what the member's body holds, and the declarations after them.
    /// </summary>
    [Fact]
    public async Task ABlockFiveThousandDeep_IsReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, "cpp:Deep cpp:Deep.run() cpp:after()\ncpp:Deep.run() bottom", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(BlockFiveThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ABlockFiveThousandDeep_IsReadWhole"/>: the ids of the nodes read, in order, then the string.</summary>
    internal static string BlockFiveThousandDeep() => SmallStack.Run(() =>
    {
        var text = string.Concat(Enumerable.Repeat("namespace { ", 5_000)) + "struct Deep { void run() { go(\"bottom\"); } }; " + new string('}', 5_000) + "\nvoid after();\n";
        var extract = Read("deep.hpp", text);

        Assert.Empty(extract.Dynamic);
        return $"{string.Join(' ', extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal))}\n{string.Join(' ', LiteralRow.Of(extract).Select(row => $"{row.Node} {row.Value}"))}";
    });

    /// <summary>
    /// A type whose template's arguments nest a hundred thousand deep - a field's, and a smart pointer's an alias stands for,
    /// each held type read on in a loop to the innermost - is read whole from a stack of a megabyte.
    /// </summary>
    [Fact]
    public async Task ATemplateTypeAHundredThousandArgumentsDeep_IsReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, "cpp:Held cpp:Tree cpp:Tree.kids", ""),
            await ChildRun.MethodAsync(typeof(CppExtractorTests), nameof(TemplateTypeAHundredThousandArgumentsDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ATemplateTypeAHundredThousandArgumentsDeep_IsReadWhole"/>: the ids of the nodes read, in order.</summary>
    internal static string TemplateTypeAHundredThousandArgumentsDeep() => SmallStack.Run(() =>
    {
        static string Nested(string template, string held) => string.Concat(Enumerable.Repeat($"{template}<", 100_000)) + held + new string('>', 100_000);
        var extract = Read("t.hpp", $"struct Tree {{\n    {Nested("Box", "Widget")} kids;\n}};\nusing Held = {Nested("std::unique_ptr", "Engine")};\n");

        Assert.Empty(extract.Dynamic);
        return string.Join(' ', extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    });

    /// <summary>
    /// A head written under each branch of a conditional over one body is read by its first head, and the body holds what
    /// every branch writes after its own head - the first branch's members, enumerators, declarations and calls among
    /// them - the head another branch repeats none of it: a class, an enumeration, a namespace and a linkage block each
    /// one node holding its members - never a nested one of its own name - and a function holds what its first head's
    /// defaults hold, and nothing of another head's.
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
            void run(int a = fast("fast")) {
                quick("quick");
            #else
            void run(int a = slow("slow")) {
            #endif
                go("go");
            }
            """);

        Assert.Equal(
            [
                "cpp:Mode", "cpp:Mode.On", "cpp:Mode.Wide", "cpp:Sock", "cpp:Sock.fd_", "cpp:Sock.h_", "cpp:Sock.send()", "cpp:api()", "cpp:closed()", "cpp:net",
                "cpp:net.open()", "cpp:net.wide()", "cpp:run(int)",
            ],
            extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(["fast", "quick", "go"], LiteralRow.Of(extract).Select(row => row.Value));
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
    }

    /// <summary>
    /// A raw string's value is what its parentheses hold as written, its delimiter and its prefix none of it, and a
    /// user-defined literal's suffix none; a parameter's default is its function's code; and nothing the code calls or names
    /// is a reference of the reader's: that is clang's to say.
    /// </summary>
    [Fact]
    public void ARawStringIsAsWritten_ADefaultIsItsFunctions_AndWhatCodeNamesIsNoReference()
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
        Assert.Empty(extract.References);
    }

    private static FileExtract Read(string path, string text) => new CppExtractor().Extract(new CodeFileInput(path, text));

    private static ExtractNode Node(FileExtract extract, string id) => Assert.Single(extract.Nodes, node => node.Id == id);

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
        new("src/reads.cpp", Reads),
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
        },
        new("tests/shape_fixture.hpp", ShapeFixture),
        new("tests/shape_test.cc", ShapeTest)
        {
            Nodes =
            [
                new("cpp:tests/shape_test.cc:shapes.ShapeTest.HasCorners", CodeNodeKinds.Member, (6, 10)),
            ],
        },
        new("tests/shape_cases.cc", ShapeCases)
        {
            Nodes =
            [
                new("cpp:tests/shape_cases.cc:shapes.Small/ShapeTest.*", CodeNodeKinds.Member, (7, 7)),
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
        new("src/older.c++", "int older() { return 1; }\n")
        {
            Nodes = [new("cpp:older()", CodeNodeKinds.Member, (1, 1))],
        },
        new("include/shapes/sum.h++", "inline int sum(int a, int b) { return a + b; }\n")
        {
            Nodes = [new("cpp:sum(int,int)", CodeNodeKinds.Member, (1, 1))],
        },
        new("include/shapes/half.tpp", "template <class T>\nT half(T of) { return of / 2; }\n")
        {
            Nodes = [new("cpp:half(T)", CodeNodeKinds.Member, (1, 2))],
        },
        new("include/shapes/same.tcc", "template <class T> T same(T of) { return of; }\n")
        {
            Nodes = [new("cpp:same(T)", CodeNodeKinds.Member, (1, 1))],
        },
        new("src/cart.cppm", "module;\n#include <vector>\nexport module shop.cart;\nexport import :part;\nimport <string>;\nimport shop.base;\nexport int total(int of);\nexport namespace shop { struct Cart { int size; }; }\nexport {\nint first() { return 1; }\n}\nexport template <class T> T same(T of) { return of; }\nint module = 1;\nmodule :private;\nint total(int of) { return of; }\n")
        {
            Nodes =
            [
                new("cpp:total(int)~2", CodeNodeKinds.Member, (7, 7)),
                new("cpp:shop", CodeNodeKinds.Namespace, (8, 8)),
                new("cpp:shop.Cart", CodeNodeKinds.Type, (8, 8)),
                new("cpp:shop.Cart.size", CodeNodeKinds.Member, (8, 8)),
                new("cpp:first()", CodeNodeKinds.Member, (10, 10)),
                new("cpp:same(T)", CodeNodeKinds.Member, (12, 12)),
                new("cpp:module", CodeNodeKinds.Member, (13, 13)),
                new("cpp:total(int)", CodeNodeKinds.Member, (15, 15)),
            ],
        },
        new("src/bodies.ixx", "export module bodies;\nexport int bodies() { return 1; }\n")
        {
            Nodes = [new("cpp:bodies()", CodeNodeKinds.Member, (2, 2))],
        },
        new("src/ccm.ccm", "export module ccm;\nexport int ccm() { return 1; }\n")
        {
            Nodes = [new("cpp:ccm()", CodeNodeKinds.Member, (2, 2))],
        },
        new("src/cxxm.cxxm", "export module cxxm;\nexport int cxxm() { return 1; }\n")
        {
            Nodes = [new("cpp:cxxm()", CodeNodeKinds.Member, (2, 2))],
        },
        new("src/plus.c++m", "export module plus;\nexport int plus() { return 1; }\n")
        {
            Nodes = [new("cpp:plus()", CodeNodeKinds.Member, (2, 2))],
        },
        new("src/mxx.mxx", "export module mxx;\nexport int mxx() { return 1; }\n")
        {
            Nodes = [new("cpp:mxx()", CodeNodeKinds.Member, (2, 2))],
        },
        new("src/mpp.mpp", "export module mpp;\nexport int mpp() { return 1; }\n")
        {
            Nodes = [new("cpp:mpp()", CodeNodeKinds.Member, (2, 2))],
        },
        new("include/shapes/none.txx", "template <class T> T none(T) { return T(); }\n")
        {
            Nodes = [new("cpp:none(T)", CodeNodeKinds.Member, (1, 1))],
        },
        new("src/colors.def", "// Each color.\nCOLOR(red)\nCOLOR(green)\n")
        {
            Nodes = [new("cpp:src/colors.def:COLOR(green)", CodeNodeKinds.Member, (3, 3))],
        },
    ];

    /// <summary>A linker's module definition, whose ending a list of macro uses has too, is no code, and is said to be what it is.</summary>
    [Theory]
    [InlineData("LIBRARY shop\nEXPORTS\n  add @1\n", true)]
    [InlineData("; what the library gives\r\n\r\nEXPORTS\r\n", true)]
    [InlineData("EXPORTS", true)]
    [InlineData("VERSION(1)\n", false)]
    [InlineData("NAMES(red)\n", false)]
    [InlineData("// colors\nCOLOR(red)\n", false)]
    [InlineData("", false)]
    public void ADefFile_IsCode_WhereItIsNoModuleDefinition(string text, bool module)
        => Assert.Equal(module ? "a module definition" : null, new CppExtractor().Extract(new CodeFileInput("src/shop.def", text)).Unread);
}
