using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Tests;

/// <summary>C's implementation over the structural scanner, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class CExtractorTests : CodeGraphExtractorContractTests<CExtractor>
{
    internal const string LexHeader = """
        /* Lexing of expressions. */
        #ifndef LEX_H
        #define LEX_H

        #include <stddef.h>
        #include "token.h"

        #define MAX_TOKEN 64
        #define IS_DIGIT(c) ((c) >= '0' && (c) <= '9')

        /** A token's kind. Two of them. */
        typedef enum token_kind {
            TOKEN_NUMBER,
            TOKEN_NAME = 2,
        } token_kind;

        typedef struct lexer {
            const char *text;
            size_t at;
            int (*peek)(struct lexer *self);
        } lexer;

        typedef int (*visit_fn)(const struct token *token, void *state);

        /// Reads the next token. Returns zero at the end.
        int lex_next(lexer *lx, struct token *out);

        extern int lex_errors;

        #endif
        """;

    internal const string TokenHeader = """
        #pragma once

        struct token {
            int kind;
            char text[32];
        };
        """;

    internal const string Lex = """
        #include <ctype.h>
        #include "lex.h"

        /* A string with an apostrophe: "it's", and a // that is no comment. */
        static const char *banner = "it's // not a comment { (";

        int lex_errors = 0;

        static int skip_ws(lexer *lx);

        static int skip_ws(lexer *lx)
        {
            while (isspace((unsigned char)lx->text[lx->at]))
                lx->at++;
            return 0;
        }

        #define TWICE(x) \
            (2 * (x))

        int lex_next(lexer *lx, struct token *out)
        {
            int (*fallback)(struct lexer *) = lx->peek;
            skip_ws(lx);
            if (IS_DIGIT(lx->text[lx->at])) {
                out->kind = TOKEN_NUMBER;
                return TWICE(1);
            }
            lx->peek(lx);
            (*fallback)(lx);
            fallback(lx);
            return lex_name(lx, out, 0);
        }

        #ifdef _WIN32
        static int open_input(const char *path) { return _open(path); }
        #else
        static int open_input(const char *path) { return open(path, 0); }
        #endif

        REGISTER_LEXER(lex_next);
        """;

    internal const string Names = """
        #include "lex.h"

        // Reads a name.
        int lex_name(lexer *lx, struct token *out, int depth)
        {
            return lex_next(lx, out) + depth;
        }
        """;

    /// <summary>
    /// Comments, string and character literals and a directive's continued lines are never read as code: a body's calls are
    /// the calls its code makes, and a macro's text its own, which alone is text that takes its name's place.
    /// </summary>
    [Fact]
    public void CommentsLiteralsAndContinuedDirectives_AreNeverReadAsCode()
    {
        var extract = Read("a.c", """
            #define NOTE "x(" \
                later(1)
            int go(void)
            {
                // first(1);
                /* second(2); { */
                const char *text = "third(3) // { (";
                char open = '(';
                return real(4);
            }
            """);

        Assert.Equal(["real"], Calls(extract, "c:go"));
        Assert.Equal(["later"], Calls(extract, "c:a.c:NOTE"));
        Assert.Equal((1, 2), Lines(extract, "c:a.c:NOTE"));
        Assert.Equal((3, 10), Lines(extract, "c:go"));
        Assert.Equal(["c:a.c:NOTE"], extract.Nodes.Where(node => node.Textual).Select(node => node.Id.Whole()));
        Assert.DoesNotContain(extract.Nodes, node => node.Name is "first" or "second" or "third" or "later");
    }

    /// <summary>
    /// Every branch of a conditional is read: a function under each of two is two nodes, each marked conditional, and one
    /// whose head is written under each over one body is read by its first head, what follows it read as ever; the include
    /// guard marks nothing and is no node.
    /// </summary>
    [Fact]
    public void EveryBranchOfAConditional_IsRead_AndWhatItHoldsMarkedConditional_ButTheIncludeGuard()
    {
        var extract = Read("g.h", """
            #ifndef GUARD_H
            #define GUARD_H

            int always(void);

            #ifdef _WIN32
            int open_it(void) { return 1; }
            #else
            int open_it(void) { return 2; }
            #endif

            #if FAST
            int pick(int a) {
            #else
            int pick(int a, int b) {
            #endif
                return 0;
            }

            int after(void) { return 0; }

            #endif
            """);

        Assert.Empty(Node(extract, "c:always").Modifiers);
        Assert.Contains("conditional", Node(extract, "c:open_it").Modifiers);
        Assert.Contains("conditional", Node(extract, "c:open_it~2").Modifiers);
        Assert.Equal((7, 9), (Node(extract, "c:open_it").Start, Node(extract, "c:open_it~2").Start));
        Assert.Equal((13, 18), Lines(extract, "c:pick"));
        Assert.Equal(1, Node(extract, "c:pick").MaxArity);
        Assert.DoesNotContain(extract.Nodes, node => node.Id == "c:pick~2");
        Assert.Equal((20, 20), Lines(extract, "c:after"));
        Assert.Empty(Node(extract, "c:after").Modifiers);
        Assert.DoesNotContain(extract.Nodes, node => node.Name == "GUARD_H");
    }

    /// <summary>
    /// What it cannot bind is marked dynamic and makes no reference: a macro standing in the place of a declaration, a call
    /// of what a macro's parameter stands for, a call through a member, through a function pointer the file shows as one
    /// and through an element; a call of a function-like macro - one the file defines, or one named as a macro is - is
    /// marked and still a call of the macro. A function pointer declared is no call, and a struct's field is no name a
    /// call by itself makes through it.
    /// </summary>
    [Fact]
    public void WhatItCannotBind_IsMarkedDynamic()
    {
        var extract = Read("d.c", """
            #define CALL(f) f()
            struct ops { int (*read)(void); };
            DECLARE_MODULE(io);
            static int run(struct ops *o, int (*cb)(int), int (*table[2])(int))
            {
                CALL(go);
                o->read();
                cb(1);
                (*cb)(2);
                int (*fallback)(int) = cb;
                table[0](3);
                MAX(1, 2);
                return done() + read();
            }
            """);

        Assert.Equal(
            [
                (1, "a call of what the macro's parameter f stands for"),
                (3, "the macro DECLARE_MODULE stands here in the place of a declaration, which is not seen"),
                (6, "a call of the function-like macro CALL, which is not expanded"),
                (7, "a call through the member read, which C makes through a function pointer"),
                (8, "a call through the function pointer cb"),
                (9, "a call through the function pointer cb"),
                (11, "a call through an element, a function pointer"),
                (12, "a call of MAX, named as a macro is - one another file defines, which is not expanded"),
            ],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)).Order());
        Assert.Equal(
            [
                (1, CFamilyReading.UnexpandedMacro), (3, CFamilyReading.UnexpandedMacro), (6, CFamilyReading.UnexpandedMacro), (7, CFamilyReading.PointerCall),
                (8, CFamilyReading.PointerCall), (9, CFamilyReading.PointerCall), (11, CFamilyReading.PointerCall), (12, CFamilyReading.UnexpandedMacro),
            ],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Kind)).Order());
        CodeGraphContract.Signed(new CExtractor(), extract, "d.c");
        Assert.Equal(["CALL", "MAX", "done", "read"], Calls(extract, "c:d.c:run"));
        Assert.Empty(Calls(extract, "c:d.c:CALL"));
    }

    /// <summary>An include in quotes is an import beside the file, then one by its path's ending standing in for it; in angle brackets one by its ending alone; one a macro names is none.</summary>
    [Fact]
    public void AnInclude_IsImportedBesideTheFile_ThenByItsEnding()
    {
        var extract = Read("src/a.c", """
            #include "net/b.h"
            #  include <sys/c.h>
            #include CONFIG_HEADER
            """);

        Assert.Equal(
            [
                new ExtractImport(CodeImportForms.Relative, "net/b.h", 1),
                new ExtractImport(CodeImportForms.Ending, "net/b.h", 1) { Fallback = true },
                new ExtractImport(CodeImportForms.Ending, "sys/c.h", 2),
            ],
            extract.Imports);
    }

    /// <summary>A header is C's where its code holds no mark of C++, C++'s where it does: a mark in a comment or a string is none, and the two tests always disagree.</summary>
    [Theory]
    [InlineData("int f(void); /* class namespace */ const char *s = \"::\";", false)]
    [InlineData("struct s { int class_count; };\n// template <class T>", false)]
    [InlineData("namespace x { int f(); }", true)]
    [InlineData("template <class T> T f(T);", true)]
    [InlineData("int a = b::c;", true)]
    [InlineData("class Shape;", true)]
    [InlineData("struct s { public: int x; };", true)]
    [InlineData("#include <vector>\nint f(void);", true)]
    [InlineData("#include <vector> // the standard's\nint f(void);", true)]
    [InlineData("#include <stdio.h>\n#include <sys/types.h>\nint f(void);", false)]
    [InlineData("static inline void pause(void) { asm volatile(\"pause\" ::: \"memory\"); }", false)]
    [InlineData("[[gnu::always_inline]] inline int f(void);", false)]
    [InlineData("#ifdef __cplusplus\nextern \"C\" {\nnamespace c_api {}\n#endif\nint f(void);\n#ifdef __cplusplus\n}\n#endif", false)]
    public void AHeadersClaim_IsDecidedByAMarkOfCppInItsCode(string probe, bool cpp)
    {
        var ofC = new CExtractor().Claims.Extensions.Single(claim => claim.Value == ".h").ContentTest!;
        var ofCpp = new CppExtractor().Claims.Extensions.Single(claim => claim.Value == ".h").ContentTest!;

        Assert.Equal((!cpp, cpp), (ofC(probe), ofCpp(probe)));
        Assert.Equal(cpp ? "cpp" : "c", CodeGraphExtractors.OfThisBuild.Route("include/x.h", probe).Extractor?.Language);
    }

    /// <summary>
    /// A name with internal linkage is its file's alone, its path in its id: a call from anywhere in its file finds it
    /// exact, the file's closed scope being one every declaration of it is written in, and a call from another file never
    /// reaches it - but a header's, which is each includer's own copy, is the repository's as its macros are. A prototype
    /// and its definition are one id - one node of two parts across files - and in one file the definition takes the id,
    /// the prototype the next, which declares it.
    /// </summary>
    [Fact]
    public void AStaticName_IsItsFilesAlone_AndAPrototype_IsItsDefinitionsNode()
    {
        var linked = CodeGraphLinker.Link(
        [
            File("src/a.h", "int shared(int);\nstatic inline int clampi(int x) { return x; }\n"),
            File("src/a.c", "#include \"a.h\"\nstatic int own(void);\nstatic int own(void) { return 0; }\nint shared(int x) { return own() + clampi(x); }\n"),
            File("src/b.c", "static int own(void) { return 1; }\nint main(void) { return shared(own()); }\n"),
        ]);

        Assert.Equal(["src/a.c", "src/a.h"], linked.Symbols.Single(symbol => symbol.Id == "c:shared").Paths.Order());
        Assert.Contains(new CodeEdge("c:src/b.c:main", "c:shared", CodeEdgeKinds.Calls, 2, CodeConfidences.Unique), linked.Edges);
        Assert.Contains(new CodeEdge("c:src/b.c:main", "c:src/b.c:own", CodeEdgeKinds.Calls, 2, CodeConfidences.Exact), linked.Edges);
        Assert.Contains(new CodeEdge("c:shared", "c:src/a.c:own", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact), linked.Edges);
        Assert.Contains(new CodeEdge("c:shared", "c:clampi", CodeEdgeKinds.Calls, 4, CodeConfidences.Unique), linked.Edges);
        Assert.Contains(new CodeEdge("c:src/a.c:own~2", "c:src/a.c:own", CodeEdgeKinds.Declares, 2, CodeConfidences.Unique), linked.Edges);
        Assert.DoesNotContain(linked.Edges, edge => edge.From == "c:src/b.c:main" && edge.To.StartsWith("c:src/a.c:", StringComparison.Ordinal));
    }

    /// <summary>A declaration's summary is the first sentence of the comments directly above it - a Doxygen brief's, the lines of a run joined - and none past a blank line or from a comment trailing the line above.</summary>
    [Fact]
    public void ASummary_IsTheFirstSentenceOfTheCommentsDirectlyAbove()
    {
        var extract = Read("s.h", """
            /**
             * @brief Opens a file. More later.
             * @param path where
             */
            int open_file(const char *path);

            // First line
            // second line.
            int two(void);

            // Apart.

            int apart(void);
            int x; // trailing note
            int y;
            """);

        Assert.Equal("Opens a file.", Node(extract, "c:open_file").Summary);
        Assert.Equal("First line second line.", Node(extract, "c:two").Summary);
        Assert.Null(Node(extract, "c:apart").Summary);
        Assert.Null(Node(extract, "c:y").Summary);
    }

    /// <summary>A function's signature is its header on one line and its arity what its parameters take: none for <c>(void)</c>, any for C's empty list, at least the fixed ones of a variadic one, as for a macro.</summary>
    [Fact]
    public void ASignature_IsItsHeaderOnOneLine_AndItsArityWhatItsParametersTake()
    {
        var extract = Read("f.c", """
            int f(void);
            int g();
            int h(int a, ...);
            #define V(x, ...) printf(x, __VA_ARGS__)
            static inline int
            f2(int a,
               int b)
            {
                return a + b;
            }
            """);

        Assert.Equal((0, 0), Arity(extract, "c:f"));
        Assert.Equal((0, null), Arity(extract, "c:g"));
        Assert.Equal((1, null), Arity(extract, "c:h"));
        Assert.Equal((1, null), Arity(extract, "c:f.c:V"));
        Assert.Equal("static inline int f2(int a, int b)", Node(extract, "c:f.c:f2").Signature);
        Assert.Equal((5, 10), Lines(extract, "c:f.c:f2"));
        Assert.Equal(8, Node(extract, "c:f.c:f2").BodyStart);
    }

    /// <summary>Each declarator after the first is of the type the first is written after, and each after a type's body of that type: none is lost for having no type before it.</summary>
    [Fact]
    public void EveryDeclaratorOfADeclaration_IsRead()
    {
        var extract = Read("d.h", """
            struct P { int x, y; };
            int a[3], b[4];
            struct F { unsigned lo : 3, hi : 5; };
            typedef struct { int v; } point_t;
            typedef struct _Foo { int w; } Foo;
            typedef enum { RED, GREEN } Color;
            typedef unsigned char u8, byte_t;
            struct S { int z; } s, *ps;
            union U { int i; float f; } u;
            """);

        Assert.Equal(
            ((string[])
            [
                "c:Color", "c:Foo", "c:F", "c:F.hi", "c:F.lo", "c:GREEN", "c:P", "c:P.x", "c:P.y", "c:RED", "c:S", "c:S.z", "c:_Foo", "c:_Foo.w",
                "c:a", "c:b", "c:byte_t", "c:point_t", "c:point_t.v", "c:ps", "c:s", "c:u8", "c:U", "c:U.f", "c:U.i", "c:u",
            ]).Order(StringComparer.Ordinal),
            extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal("struct", Node(extract, "c:point_t").SubKind);
        Assert.Equal("union", Node(extract, "c:U").SubKind);
        Assert.Equal("typedef", Node(extract, "c:Foo").SubKind);
        Assert.Contains(extract.References, reference => reference is { Kind: CodeEdgeKinds.References, Name: "_Foo" } && reference.From.Is("c:Foo"));
    }

    /// <summary>A bracket one branch of a conditional leaves open and no other does is read as holding nothing, marked dynamic: what follows the conditional is read as it stands.</summary>
    [Fact]
    public void ABracketOneBranchLeavesOpen_NeverRunsOverWhatFollows()
    {
        var extract = Read("u.c", """
            #if 0
            this is not ( code
            #endif
            int ok(void) { return done(); }
            """);

        Assert.Equal(["c:ok"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal((4, 4), Lines(extract, "c:ok"));
        Assert.Equal(["done"], Calls(extract, "c:ok"));
        Assert.Contains(extract.Dynamic, dynamic => dynamic is { Line: 2, Why: "a bracket one branch of a conditional leaves open and no other does: read as holding nothing", Kind: CFamilyReading.OpenBranch });
        CodeGraphContract.Signed(new CExtractor(), extract, "u.c");
    }

    /// <summary>An include guard is read as one written <c>#ifndef</c>, <c>#if !defined X</c> or <c>#if !defined(X)</c>, after a <c>#pragma once</c> too: its macro no node, what it holds marked no conditional.</summary>
    [Theory]
    [InlineData("#ifndef UTIL_H\n#define UTIL_H\nint util(void);\n#endif\n")]
    [InlineData("#pragma once\n#ifndef UTIL_H\n#define UTIL_H\nint util(void);\n#endif\n")]
    [InlineData("#if !defined UTIL_H\n#define UTIL_H\nint util(void);\n#endif\n")]
    [InlineData("#pragma once\n#if !defined(UTIL_H)\n#define UTIL_H\nint util(void);\n#endif\n")]
    public void AnIncludeGuard_IsReadInEachOfItsForms(string text)
    {
        var extract = Read("util.h", text);

        Assert.Equal(["c:util"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Empty(Node(extract, "c:util").Modifiers);
    }

    /// <summary>A name written as a macro is, alone on its line before a declaration that names its own type, is a macro standing there: marked, and no part of that declaration.</summary>
    [Fact]
    public void AMacroAloneOnItsLine_BeforeADeclaration_IsNoPartOfIt()
    {
        var extract = Read("g.h", """
            G_BEGIN_DECLS
            GType foo_get_type (void);
            G_END_DECLS
            """);

        Assert.Equal("GType foo_get_type (void)", Node(extract, "c:foo_get_type").Signature);
        Assert.Equal((2, 2), Lines(extract, "c:foo_get_type"));
        Assert.Equal([1, 3], extract.Dynamic.Select(dynamic => dynamic.Line));
    }

    /// <summary>
    /// A type defined after the specifiers of what is declared with it is read with its members, and its variables take
    /// those specifiers - <c>static</c> its file's alone, <c>extern</c> declared only; an unnamed struct's members at a
    /// file's scope name nothing, and its variable is read.
    /// </summary>
    [Fact]
    public void ATypeDefinedAfterSpecifiers_IsRead_ItsVariablesTakingThem()
    {
        var extract = Read("x.c", """
            static const struct op { const char *n; int (*f)(int); } ops[] = {{"a", fa}};
            static struct { int a; } state;
            extern struct ext { int e; } shared;
            """);

        Assert.Equal(
            ["c:ext", "c:ext.e", "c:op", "c:op.f", "c:op.n", "c:shared", "c:x.c:ops", "c:x.c:state"],
            extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.True(Node(extract, "c:shared").Prototype);
        Assert.False(Node(extract, "c:x.c:ops").Prototype);
        Assert.Equal("op", Node(extract, "c:x.c:ops").ValueType);
    }

    /// <summary>A macro after specifiers, where a declaration begins, stands in the place of one: marked, and no function.</summary>
    [Fact]
    public void AMacroAfterSpecifiers_StandsInThePlaceOfADeclaration()
    {
        var extract = Read("m.c", "static DEFINE_MUTEX(lock);\nstatic LIST_HEAD(queue);\nstatic inline int ok(void) { return 1; }\n");

        Assert.Equal(["c:m.c:ok"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal([1, 2], extract.Dynamic.Select(dynamic => dynamic.Line));
    }

    /// <summary>
    /// A macro between specifiers and the declaration it is a part of is marked and passed over, and the declaration read
    /// with those specifiers: <c>static</c> makes it its file's alone.
    /// </summary>
    [Fact]
    public void AMacroBetweenSpecifiersAndADeclaration_IsPassedOver_ItsSpecifiersTheDeclarations()
    {
        var extract = Read("m.c", "static EXPORT(1) int count;\nstatic EXPORT(2) ALIGNED(8) int twice(void) { return 2; }\nstatic EXPORT(int) third(void) { bar(); }\n");

        Assert.Equal(["c:m.c:count", "c:m.c:third", "c:m.c:twice"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
        Assert.Equal(
            [(1, "the macro EXPORT stands in a declaration, which is not expanded"), (2, "the macro EXPORT stands in a declaration, which is not expanded"), (2, "the macro ALIGNED stands in a declaration, which is not expanded"), (3, "the macro EXPORT stands in a declaration, which is not expanded")],
            extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why)));
        Assert.Equal(Enumerable.Repeat(CFamilyReading.UnexpandedMacro, 4), extract.Dynamic.Select(dynamic => dynamic.Kind));
        CodeGraphContract.Signed(new CExtractor(), extract, "m.c");
        Assert.Equal(["bar"], Calls(extract, "c:m.c:third"));
    }

    /// <summary>
    /// An unnamed struct's or union's members are the type's that holds it where no member is declared of it - C11's
    /// anonymous members - and no name of that type where one is: <c>union { ... } data;</c> holds its own.
    /// </summary>
    [Fact]
    public void AnUnnamedTypesMembers_AreItsHolders_OnlyWhereNoMemberIsDeclaredOfIt()
    {
        var extract = Read("u.c", "struct msg { int type; union { int i; float f; } data; struct { int x; }; };\n");

        Assert.Equal(["c:msg", "c:msg.data", "c:msg.type", "c:msg.x"], extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    }

    /// <summary>C has no operators to name: <c>operator</c> is a name like any other, its <c>=</c> an initializer's.</summary>
    [Fact]
    public void AnOperatorWord_IsAnyNameOfC()
    {
        var extract = Read("o.c", "int operator = compute();\n");

        Assert.Equal([("c:operator", "variable")], extract.Nodes.Select(node => (node.Id.Whole(), node.SubKind)));
        Assert.Equal(["compute"], Calls(extract, "c:operator"));
    }

    /// <summary>A file a generator writes is answered generated by what its first lines say, as the generator writes it.</summary>
    [Fact]
    public void GeneratedC_IsAnsweredGenerated_ByItsFirstLines()
    {
        Assert.Equal("its first lines say DO NOT EDIT, as a generator writes", Read("a.c", "/* Generated by a tool. DO NOT EDIT. */\nint x;\n").Generated);
        Assert.Equal("its first lines say DO NOT MODIFY BY HAND, as a generator writes", Read("a.h", "// GENERATED CODE - DO NOT MODIFY BY HAND\nint x;\n").Generated);
        Assert.Equal("its first lines say @generated, as a generator writes", Read("a.h", "// @generated by a tool\nint x;\n").Generated);
        Assert.Null(Read("a.c", "int x;\n").Generated);
    }

    /// <summary>
    /// Declarations nested five thousand blocks deep are read whole from a stack of a megabyte - each block's walked on the
    /// reader's stack of walks (<see cref="ScanStack"/>), never by a call a block - marking nothing dynamic: the type named
    /// at the bottom, its field and the member declared of it are its holder's, and the declarations after it are read.
    /// </summary>
    [Fact]
    public async Task ABlockFiveThousandDeep_IsReadWhole()
    {
        Assert.Equal(
            new ChildRunAnswer(0, "c:after c:outer c:outer.in c:outer.inner c:outer.inner.x", ""),
            await ChildRun.MethodAsync(typeof(CExtractorTests), nameof(BlockFiveThousandDeep), TestContext.Current.CancellationToken));
    }

    /// <summary>The child of <see cref="ABlockFiveThousandDeep_IsReadWhole"/>: the ids of the nodes read, in order.</summary>
    internal static string BlockFiveThousandDeep() => SmallStack.Run(() =>
    {
        var text = "struct outer { " + string.Concat(Enumerable.Repeat("struct { ", 5_000)) + "struct inner { int x; } in; " + string.Concat(Enumerable.Repeat("}; ", 5_000)) + "};\nint after(void);\n";
        var extract = Read("n.h", text);

        Assert.Empty(extract.Dynamic);
        return string.Join(' ', extract.Nodes.Select(node => node.Id.Whole()).Order(StringComparer.Ordinal));
    });

    /// <summary>
    /// A typedef's struct or a function whose head is written under each branch of a conditional over one body is one
    /// node holding what every branch writes after its own head - the first branch's fields and calls among them - the
    /// head another branch repeats none of its body: never a nested type of its own name.
    /// </summary>
    [Fact]
    public void AHeadUnderEachBranch_IsOneNode_HoldingWhatEveryBranchWritesAfterIt()
    {
        var extract = Read("t.c", """
            #ifdef PACKED
            typedef struct foo {
                char pad;
            #else
            typedef struct foo {
            #endif
                int x;
            } foo_t;
            #ifdef _WIN32
            int net_init(void) {
                WSAStartup(MAKEWORD(2,2), &wsa);
            #else
            int net_init(void) {
                signal_off();
            #endif
                return setup();
            }
            """);

        Assert.Equal(
            [("c:foo", "struct", null), ("c:foo.pad", "field", "c:foo"), ("c:foo.x", "field", "c:foo"), ("c:foo_t", "typedef", null), ("c:net_init", "function", null)],
            extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind, node.Parent?.Whole())));
        Assert.Equal(["WSAStartup", "MAKEWORD", "signal_off", "setup"], Calls(extract, "c:net_init"));
    }

    /// <summary>
    /// An old-style definition's parameters are read in every form C declares one in - a function pointer in parentheses
    /// with a star, an array's pointer, a storage class, two declarators of one type, a pointer to a pointer - and a call
    /// through a function pointer among them is marked dynamic, as one through any is; none declares anything of the file's.
    /// </summary>
    [Fact]
    public void AnOldStyleDefinitionsParameters_AreReadInEveryFormOfDeclarator()
    {
        var extract = Read("sort.c", """
            void sort(base, n, cmp)
                char *base;
                int n;
                int (*cmp)();
            {
                run(base);
                cmp(base, base);
            }

            int serve(handler, rows, x, a, b, argv)
                void (*handler)();
                int (*rows)[10];
                register int x;
                int a, b;
                char **argv;
            {
                return handler();
            }
            """);

        Assert.Equal([("c:serve", (6, 6)), ("c:sort", (3, 3))], extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), Arity(extract, node.Id.Whole()))));
        Assert.Equal([((1, 8), 5), ((10, 18), 16)], new[] { "c:sort", "c:serve" }.Select(id => (Lines(extract, id), Node(extract, id).BodyStart)));
        Assert.Equal(["run"], Calls(extract, "c:sort"));
        Assert.Empty(Calls(extract, "c:serve"));
        Assert.Equal([(7, "a call through the function pointer cmp", CFamilyReading.PointerCall), (17, "a call through the function pointer handler", CFamilyReading.PointerCall)], extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why, dynamic.Kind)));
        CodeGraphContract.Signed(new CExtractor(), extract, "sort.c");
    }

    /// <summary>
    /// A bit-field of an enumeration's type - <c>enum pipe_format format:16;</c>, as GCC lets C write one - is a field of
    /// that type: a type's keyword before two names and a colon defines no type where no body follows.
    /// </summary>
    [Fact]
    public void AnEnumerationsBitField_IsAField()
    {
        var extract = Read("p.h", "struct pipe { enum pipe_format format:16; unsigned bound:1; };\n");

        Assert.Equal([("c:pipe", "struct"), ("c:pipe.bound", "field"), ("c:pipe.format", "field")], extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind!)));
        Assert.Equal("pipe_format", Node(extract, "c:pipe.format").ValueType);
    }

    /// <summary>
    /// In C no brace initialises a declarator's name, so a type's keyword before two names and a brace defines the last,
    /// an attribute macro written in small letters before it: <c>struct __packed hdr { ... };</c> is hdr with its fields.
    /// </summary>
    [Fact]
    public void ATypeAfterAnAttributeMacroInSmallLetters_IsDefined()
    {
        var extract = Read("h.c", "struct __packed hdr { int a; };\n");

        Assert.Equal([("c:hdr", "struct"), ("c:hdr.a", "field")], extract.Nodes.Select(node => (node.Id.Whole(), node.SubKind!)));
    }

    /// <summary>
    /// A list of macro uses with no semicolon between them - an X-macro list, QEMU's helper definitions, a use repeated -
    /// is read in time linear in its length: what probes each for an old-style definition stops at the first token none
    /// could be - a use's group that names no parameter, or the token after one that does - never walking on to the next
    /// semicolon or the end, and each use is marked a macro standing in a declaration's place.
    /// </summary>
    [Fact]
    public void AListOfMacroUses_IsReadInLinearTime()
    {
        const int Uses = 20_000;
        var text = string.Concat(Enumerable.Range(0, Uses).Select(at => (at % 4) switch
        {
            0 => $"X(color{at})\n",
            1 => $"DEF_HELPER_2(helper{at}, i32, env)\n",
            _ => "X(red)\n",
        }));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var extract = Read("x.h", text);

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Empty(extract.Nodes);
        Assert.Equal(Enumerable.Range(1, Uses), extract.Dynamic.Select(dynamic => dynamic.Line));
    }

    /// <summary>
    /// A function defined in the old style - its parameters' names alone in its list, each declared after it, as vendored
    /// zlib writes - is a function taking as many as its list names, its body's calls its own and its parameters' types
    /// referenced; their declarations declare nothing of the file's. One of an implicit int, and pointers declared after
    /// their list, are read alike.
    /// </summary>
    [Fact]
    public void AnOldStyleDefinition_IsAFunction_ItsParametersDeclarationsNoneOfTheFiles()
    {
        var extract = Read("deflate.c", """
            int ZEXPORT deflateInit_(strm, level)
                z_streamp strm;
                int level;
            {
                return helper(strm);
            }

            main(argc, argv)
                int argc;
                char **argv;
            {
                run(argv);
            }

            int after(void) { return done(); }
            """);

        Assert.Equal(
            [("c:after", "function"), ("c:deflate.c:main", "function"), ("c:deflateInit_", "function")],
            extract.Nodes.OrderBy(node => node.Id.Whole(), StringComparer.Ordinal).Select(node => (node.Id.Whole(), node.SubKind!)));
        Assert.Equal("int ZEXPORT deflateInit_(strm, level) z_streamp strm; int level;", Node(extract, "c:deflateInit_").Signature);
        Assert.Equal(((1, 6), 4), (Lines(extract, "c:deflateInit_"), Node(extract, "c:deflateInit_").BodyStart));
        Assert.Equal(((2, 2), (2, 2)), (Arity(extract, "c:deflateInit_"), Arity(extract, "c:deflate.c:main")));
        Assert.Equal(
            [("c:deflateInit_", CodeEdgeKinds.References, "z_streamp"), ("c:deflateInit_", CodeEdgeKinds.Calls, "helper"), ("c:deflate.c:main", CodeEdgeKinds.Calls, "run"), ("c:after", CodeEdgeKinds.Calls, "done")],
            extract.References.Select(reference => (reference.From.Whole(), reference.Kind, reference.Name)));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A string's value is what C reads of it, each kept with its line and the node whose code holds it: a prefixed one's
    /// without its prefix, its escapes decoded - a run of byte escapes read as UTF-8, a wide string's hex escape a
    /// character's code, a backslash before a line break joining the lines - and a character constant, <c>'RIFF'</c> among
    /// them, no string at all.
    /// </summary>
    [Fact]
    public void AStringsValue_IsWhatCReadsOfIt_APrefixedOnesAndOneWithEscapesAmongThem()
    {
        var extract = Read("src/t.c", """
            const wchar_t *title = L"Main Window";
            const char *bytes = u8"abc def";
            const wchar_t *smile = L"smile \x263A";

            int main(void)
            {
                printf("could not open %s\n", "tab\there");
                puts("caf\xc3\xa9 \101\102C");
                puts("one \
            two");
                int tag = 'RIFF';
                return 0;
            }
            """);

        Assert.Equal(
            [
                new LiteralRow("Main Window", 1, "c:title"),
                new LiteralRow("abc def", 2, "c:bytes"),
                new LiteralRow("smile \u263a", 3, "c:smile"),
                new LiteralRow("could not open %s\n", 7, "c:src/t.c:main"),
                new LiteralRow("tab\there", 7, "c:src/t.c:main"),
                new LiteralRow("caf\u00e9 ABC", 8, "c:src/t.c:main"),
                new LiteralRow("one two", 9, "c:src/t.c:main"),
            ],
            LiteralRow.Of(extract));
    }

    /// <summary>
    /// What a declaration names is no use - a macro's parameter in its text, a function pointer's own parameters, a local
    /// function pointer wherever it is read, a type a <c>struct</c> or an <c>enum</c> names and one a declaration is
    /// written with - while a receiver's first name the code reads is, and so is each branch of a conditional, its colon
    /// no label's.
    /// </summary>
    [Fact]
    public void ADeclarationIsNoUse_ButAReceiversFirstNameAndAConditionalsBranchesAre()
    {
        var extract = Read("src/t.c", """
            #define TWICE(x) ((x) * 2)

            struct lexer
            {
                int (*peek)(struct lexer *self, int code);
            };

            struct settings { int verbose; } config;

            enum Kind { One, Two }; typedef struct lexer Lexer;

            static int (*handler)(int code) = on_code;

            int take(struct lexer *lx, int c)
            {
                int (*fallback)(struct lexer *self, int code) = lx->peek;
                enum Kind which = One;
                config.verbose = TWICE(c);
                if (fallback == 0) return c;
                int size = sizeof(struct lexer);
                Lexer copy = *lx;
                (*fallback)(lx);
                return c ? COUNT : LIMIT;
            }
            """);

        Assert.Equal(
            [
                ("c:src/t.c:handler", "on_code", 12, ""), ("c:take", "peek", 16, "type lexer"), ("c:take", "One", 17, ""), ("c:take", "config", 18, ""),
                ("c:take", "verbose", 18, "value config"), ("c:take", "COUNT", 23, ""), ("c:take", "LIMIT", 23, ""),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.From.Whole(), reference.Name, reference.Line, $"{reference.Qualifier?.Kind} {reference.Qualifier?.Name}".Trim())));
    }

    /// <summary>
    /// Every declarator of a declaration declares a variable - <c>int a = 1, *b, c[2]</c>, a <c>for</c>'s among them - and
    /// none is a use, while what their values read is.
    /// </summary>
    [Fact]
    public void EachDeclaratorOfADeclaration_IsAVariable_AndNoUse()
    {
        var extract = Read("src/t.c", """
            int sum(void)
            {
                int a = 1, *b = &total, c[2] = { first, second };
                for (int i = 0, j = LIMIT; i < j; i++) { }
                return a + *b + c[0];
            }
            """);

        Assert.Equal(
            [("total", 3), ("first", 3), ("second", 3), ("LIMIT", 4)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Line)));
    }

    /// <summary>
    /// A type a body writes - a declaration's, a cast's, a <c>sizeof</c>'s - is a reference and no use, while a name in
    /// those parentheses the file declares as a value is one: a <c>sizeof</c> of a table, of a macro, and a parenthesis
    /// that subtracts. A type's users are what reads it, never each declaration that mentions it.
    /// </summary>
    [Fact]
    public void ATypeABodyWrites_IsAReference_AndAValueInParenthesesAUse()
    {
        var extract = Read("src/t.c", """
            typedef struct node Node;
            static int table[4];
            #define LIMIT 4

            int take(void *p)
            {
                char buf[16];
                Node *n = (Node *)p;
                int s = sizeof(Node) + sizeof(buf) + sizeof(table) + sizeof(LIMIT);
                struct node *m = (struct node *)p;
                int d = (s) - 1;
                return (int)d + (Shape)s;
            }
            """);

        Assert.Equal(
            [
                (CodeEdgeKinds.References, "Node", 8), (CodeEdgeKinds.References, "Node", 8), (CodeEdgeKinds.References, "Node", 9), (CodeEdgeKinds.Uses, "table", 9),
                (CodeEdgeKinds.Uses, "LIMIT", 9), (CodeEdgeKinds.References, "node", 10), (CodeEdgeKinds.References, "node", 10), (CodeEdgeKinds.References, "Shape", 12),
            ],
            extract.References.Where(reference => reference.From == "c:take").Select(reference => (reference.Kind, reference.Name, reference.Line)));
    }

    /// <summary>
    /// An enumerator's value is its enumerator's code, what it reads a use of each name: one of the enumerators before it
    /// and a macro among them. The values an enumeration is made of are read as C# reads them.
    /// </summary>
    [Fact]
    public void AnEnumeratorsValue_IsTheEnumeratorsCode()
    {
        var extract = Read("src/t.c", """
            enum Kind { One = BASE + 1, Two = One | MASK, Three };
            """);

        Assert.Equal(
            [("c:One", "BASE", 1), ("c:Two", "One", 1), ("c:Two", "MASK", 1)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.From.Whole(), reference.Name, reference.Line)));
    }

    /// <summary>A label a <c>goto</c> names is a jump's target and no use, while what the code reads around it is one.</summary>
    [Fact]
    public void ALabelAGotoNames_IsNoUse()
    {
        var extract = Read("src/t.c", """
            int run(int x)
            {
                if (x) goto out;
                x = LIMIT;
            out:
                return x;
            }
            """);

        Assert.Equal(
            [("LIMIT", 4)],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.Name, reference.Line)));
    }

    /// <summary>
    /// A raw string is read in C as GCC's GNU dialects - its default - read one: its value what its parentheses hold as
    /// written, its prefix no name the code reads.
    /// </summary>
    [Fact]
    public void ARawString_IsReadAsGccReadsOneInC()
    {
        var extract = Read("src/t.c", """
            const char *pattern = R"(\d+ raw in c)";
            """);

        Assert.Equal([new LiteralRow("\\d+ raw in c", 1, "c:pattern")], LiteralRow.Of(extract));
        Assert.Empty(extract.References);
    }

    private static FileExtract Read(string path, string text) => new CExtractor().Extract(new CodeFileInput(path, text));

    private static CodeGraphFile File(string path, string text) => new(path, "c", Read(path, text));

    private static ExtractNode Node(FileExtract extract, string id) => Assert.Single(extract.Nodes, node => node.Id == id);

    private static (int, int) Lines(FileExtract extract, string id) => (Node(extract, id).Start, Node(extract, id).End);

    private static (int?, int?) Arity(FileExtract extract, string id) => (Node(extract, id).MinArity, Node(extract, id).MaxArity);

    private static IEnumerable<string> Calls(FileExtract extract, string from)
        => extract.References.Where(reference => reference.From == from && reference.Kind == CodeEdgeKinds.Calls).Select(reference => reference.Name);

    private const string Reads = """
        /* One table of the reads. */
        const char *greeting = "hello world";

        static int count = 0;

        enum Kind { One, Two = One + 1 };

        int take(int local)
        {
            int own = 4;
            count += local + own;
            enum Kind which = One;
            switch (which)
            {
            case One:
                count += 1;
            }
            return greeting == " padding " ? count : 0;
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("src/reads.c", Reads)
        {
            Edges =
            [
                // An enumerator's value read by its enumerator, a file-scope variable read bare, a local's type a
                // reference, an enum's member in a case, a pointer's value compared, and a conditional's branch read.
                new("c:Two", "c:One", CodeEdgeKinds.Uses, 6, CodeConfidences.Unique),
                new("c:take", "c:src/reads.c:count", CodeEdgeKinds.Uses, 11, CodeConfidences.Exact),
                new("c:take", "c:Kind", CodeEdgeKinds.References, 12, CodeConfidences.Unique),
                new("c:take", "c:One", CodeEdgeKinds.Uses, 12, CodeConfidences.Unique),
                new("c:take", "c:One", CodeEdgeKinds.Uses, 15, CodeConfidences.Unique),
                new("c:take", "c:greeting", CodeEdgeKinds.Uses, 18, CodeConfidences.Unique),
                new("c:take", "c:src/reads.c:count", CodeEdgeKinds.Uses, 18, CodeConfidences.Exact),
            ],
        },
        new("src/lex.h", LexHeader)
        {
            Nodes =
            [
                new("c:MAX_TOKEN", CodeNodeKinds.Member, (8, 8)),
                new("c:IS_DIGIT", CodeNodeKinds.Member, (9, 9)),
                new("c:token_kind", CodeNodeKinds.Type, (12, 15)),
                new("c:TOKEN_NUMBER", CodeNodeKinds.Member, (13, 13)),
                new("c:TOKEN_NAME", CodeNodeKinds.Member, (14, 14)),
                new("c:lexer", CodeNodeKinds.Type, (17, 21)),
                new("c:lexer.text", CodeNodeKinds.Member, (18, 18)),
                new("c:lexer.peek", CodeNodeKinds.Member, (20, 20)),
                new("c:visit_fn", CodeNodeKinds.Type, (23, 23)),
                new("c:lex_next", CodeNodeKinds.Member, (26, 26)),
                new("c:lex_errors", CodeNodeKinds.Member, (28, 28)),
            ],
            Edges =
            [
                new("file:src/lex.h", "file:src/token.h", CodeEdgeKinds.Imports, 6, CodeConfidences.Exact),
                new("c:lex_next", "c:lexer", CodeEdgeKinds.References, 26, CodeConfidences.Unique),
                new("c:lex_next", "c:token", CodeEdgeKinds.References, 26, CodeConfidences.Unique),
            ],
        },
        new("src/token.h", TokenHeader)
        {
            Nodes =
            [
                new("c:token", CodeNodeKinds.Type, (3, 6)),
                new("c:token.kind", CodeNodeKinds.Member, (4, 4)),
                new("c:token.text", CodeNodeKinds.Member, (5, 5)),
            ],
        },
        new("src/lex.c", Lex)
        {
            Nodes =
            [
                new("c:src/lex.c:banner", CodeNodeKinds.Member, (5, 5)),
                new("c:lex_errors", CodeNodeKinds.Member, (7, 7)),
                new("c:src/lex.c:skip_ws", CodeNodeKinds.Member, (11, 16)),
                new("c:src/lex.c:skip_ws~2", CodeNodeKinds.Member, (9, 9)),
                new("c:src/lex.c:TWICE", CodeNodeKinds.Member, (18, 19)),
                new("c:lex_next", CodeNodeKinds.Member, (21, 33)),
                new("c:src/lex.c:open_input", CodeNodeKinds.Member, (36, 36)),
                new("c:src/lex.c:open_input~2", CodeNodeKinds.Member, (38, 38)),
            ],
            Edges =
            [
                new("file:src/lex.c", "file:src/lex.h", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
                new("c:lex_next", "c:src/lex.c:skip_ws", CodeEdgeKinds.Calls, 24, CodeConfidences.Exact),
                new("c:lex_next", "c:IS_DIGIT", CodeEdgeKinds.Calls, 25, CodeConfidences.Unique),
                new("c:lex_next", "c:src/lex.c:TWICE", CodeEdgeKinds.Calls, 27, CodeConfidences.Exact),
                new("c:lex_next", "c:lex_name", CodeEdgeKinds.Calls, 32, CodeConfidences.Unique),
                new("c:src/lex.c:skip_ws~2", "c:src/lex.c:skip_ws", CodeEdgeKinds.Declares, 9, CodeConfidences.Unique),
            ],
        },
        new("src/names.c", Names)
        {
            Nodes =
            [
                new("c:lex_name", CodeNodeKinds.Member, (4, 7)),
            ],
            Edges =
            [
                new("c:lex_name", "c:lex_next", CodeEdgeKinds.Calls, 6, CodeConfidences.Unique),
            ],
        },
    ];
}
