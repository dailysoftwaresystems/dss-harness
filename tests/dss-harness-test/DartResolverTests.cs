using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Dart's resolver binds each name to what the analyzer of the project's own SDK binds it to, never by its spelling: a same-named
/// member of another type is no reference, what an interface's member runs is a dispatch the analyzer says, and what it cannot tell -
/// a member of a value declared <c>dynamic</c>, code in error - is said where it stands, links to nothing and chooses no test.
/// </summary>
public sealed class DartResolverTests
{
    private const string Lib = "lib/shapes.dart";
    private const string Use = "lib/use.dart";

    /// <summary>
    /// A call is linked to the member the analyzer binds it to alone: of two classes that declare a member of one name, the one the
    /// other declares is no reference - and a call through an interface is linked to the interface's member, answered by the member
    /// that implements it as a dispatch. A constructor, a getter, an operator, a static, an extension's member and what a cascade
    /// calls are each bound so, through an import's prefix and an export alike.
    /// </summary>
    [Fact]
    public async Task AName_IsBoundToWhatTheAnalyzerBindsItTo_NeverToAnotherOfItsName_AndAnInterfacesMemberDispatches()
    {
        using var tree = new DartTree(null, (Lib, """
            abstract class Shape {
              double area();
            }
            class Circle implements Shape {
              Circle(this.r);
              Circle.unit() : this(1);
              final double r;
              @override
              double area() => r * r;
              Circle operator +(Circle other) => Circle(r + other.r);
              static int made = 0;
            }
            class Other {
              double area() => 0;
            }
            extension Doubled on Shape {
              double twice() => area() * 2;
            }
            """), ("lib/all.dart", "export 'shapes.dart';\n"), (Use, """
            import 'all.dart' as all;
            import 'all.dart' show Doubled;

            double of(all.Shape shape) => shape.area();
            double made() => all.Circle(2).area();
            all.Circle sum() => all.Circle.unit() + all.Circle(3);
            void count() {
              all.Circle.made++;
              all.Circle.unit()..twice();
            }
            """));

        await tree.BindAsync();
        var use = tree[Use];

        Assert.True(use.Bound);
        Assert.Empty(use.Dynamic);
        Assert.Equal(["references outside:dart:core:double", "references dart:lib/shapes.dart.Shape", "calls dart:lib/shapes.dart.Shape.area"], DartTree.Links(use, "dart:lib/use.dart.of"));
        Assert.Equal(["references outside:dart:core:double", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.new", "calls dart:lib/shapes.dart.Circle.area"], DartTree.Links(use, "dart:lib/use.dart.made"));
        Assert.Equal(
            ["references dart:lib/shapes.dart.Circle", "references dart:lib/shapes.dart.Circle", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.unit", "calls dart:lib/shapes.dart.Circle.operator+", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.new"],
            DartTree.Links(use, "dart:lib/use.dart.sum"));
        Assert.Equal(
            ["references dart:lib/shapes.dart.Circle", "uses dart:lib/shapes.dart.Circle.made", "calls outside:dart:core:num.operator+", "references dart:lib/shapes.dart.Circle", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.unit", "calls dart:lib/shapes.dart.Doubled.twice"],
            DartTree.Links(use, "dart:lib/use.dart.count"));
        Assert.Equal([new ExtractEdge("dart:lib/shapes.dart.Shape.area", "dart:lib/shapes.dart.Circle.area", CodeEdgeKinds.Dispatches, 8)], tree[Lib].Edges);

        var linked = tree.Linked();

        EdgeAssert.Held(new CodeEdge("dart:lib/use.dart.of", "dart:lib/shapes.dart.Shape.area", CodeEdgeKinds.Calls, 4, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("dart:lib/shapes.dart.Shape.area", "dart:lib/shapes.dart.Circle.area", CodeEdgeKinds.Dispatches, 8, CodeConfidences.Exact), linked);
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind != CodeEdgeKinds.Contains && edge.To == "dart:lib/shapes.dart.Other.area");
    }

    /// <summary>
    /// A member of a value declared <c>dynamic</c> is linked to nothing, though the package declares one member of its name alone, and
    /// said where it stands, an operator's and an index's too; a name the code declares nowhere is said with the analyzer's own words;
    /// a call through a value says what it runs is not followed. No test is chosen for any of them.
    /// </summary>
    [Fact]
    public async Task WhatTheAnalyzerCannotTell_IsSaid_LinksToNothing_AndChoosesNoTest()
    {
        using var tree = new DartTree(null, (Lib, "class Circle {\n  double lonely() => 1;\n  int operator [](int at) => at;\n}\n"), (Use, """
            void untyped(dynamic d, void Function() run) {
              d.lonely();
              d + 1;
              d[0];
              gone();
              run();
              (1, two: 2).two;
            }
            """), ("test/use_test.dart", """
            import 'package:shop/use.dart';
            import 'package:test/test.dart';
            void main() {
              test('untyped', () { untyped(null, () {}); });
            }
            """));

        await tree.BindAsync();

        Assert.Equal([], DartTree.Links(tree[Use], "dart:lib/use.dart.untyped"));
        Assert.Equal(
            [
                "2 dynamic-value: lonely of a value of the type dynamic, which Dart looks up as it runs",
                "3 dynamic-value: the operator + on a value of the type dynamic, which Dart looks up as it runs",
                "4 dynamic-value: the operator [] on a value of the type dynamic, which Dart looks up as it runs",
                "6 function-value: a call through the value run: which function it holds, or the call its type declares, is not followed",
                "5 compile-error: undefined_function: The function 'gone' isn't defined.",
            ],
            DartTree.Marks(tree[Use]));

        var affected = tree.Affecting().Affected(Lib, "dart:lib/shapes.dart.Circle.lonely");

        Assert.Empty(affected.Tests);
        Assert.Equal(["dart:test/use_test.dart.main.'untyped'"], tree.Affecting().Affected(Use).Tests.Select(test => test.Id).Where(id => id.EndsWith('\'')));
    }

    /// <summary>
    /// Each form a name is written in is bound to its declaration: through an import's prefix, a filter an export lets through, a
    /// part and its library with their private names, a constructor after a type's arguments, a write - its setter's, and its
    /// getter's too where it is changed in place -, a super's member, an object pattern's getters, a constant a case matches by, a
    /// tear-off. What a body declares itself - a local, a parameter, a local function, a label, a type parameter - is no
    /// reference, and neither is an argument's name.
    /// </summary>
    [Fact]
    public async Task EachFormOfAName_IsBoundToItsDeclaration_AndWhatABodyDeclaresIsNoReference()
    {
        using var tree = new DartTree(null, ("lib/a.dart", """
            library;
            import 'src/b.dart' as b;
            import 'src/b.dart' show Tint;
            part 'src/part.dart';
            int _hidden = 0;
            int made<T>(T given, {int size = 1}) => size;
            """), ("lib/src/part.dart", """
            part of '../a.dart';
            int fromPart() => _hidden + b.limit;
            """), ("lib/src/b.dart", """
            const limit = 3;
            enum Tint { red, green }
            class Box<T> {
              Box.of(this.held);
              T held;
              int get size => 1;
              set size(int value) {}
              void open() {}
            }
            class Lid extends Box<int> {
              Lid() : super.of(1);
              @override
              void open() { super.open(); }
            }
            """), ("lib/forms.dart", """
            import 'a.dart';
            import 'src/b.dart' as b show Box, Tint, limit;

            void constructs() { b.Box<int>.of(1); const <String, b.Tint>{}; }
            void writes(b.Box<int> box) { box.size = 1; box.size += 2; box..held = 3; }
            int reads(Object o) {
              if (o case b.Box(size: > b.limit, :var held)) return 1;
              return switch (o) { b.Tint.red => 1, _ => 2 };
            }
            Function tears() => made<int>;
            int locals(int given) {
              final (first, second) = (given, given);
              int twice(int of) => of * 2;
              outer: for (var i = 0, j = first; i < j; i++) { if (i == second) continue outer; }
              return twice(made(given, size: first));
            }
            """));

        await tree.BindAsync();
        var forms = tree["lib/forms.dart"];

        Assert.Empty(forms.Dynamic);
        Assert.Equal(["uses dart:lib/a.dart._hidden", "calls outside:dart:core:num.operator+", "uses dart:lib/src/b.dart.limit"], Of(tree["lib/src/part.dart"], "dart:lib/a.dart.fromPart"));
        Assert.Equal(["calls dart:lib/src/b.dart.Box.open"], Of(tree["lib/src/b.dart"], "dart:lib/src/b.dart.Lid.open").Where(link => link.StartsWith("calls", StringComparison.Ordinal)));
        Assert.Equal(["references dart:lib/src/b.dart.Box", "instantiates dart:lib/src/b.dart.Box", "calls dart:lib/src/b.dart.Box.of", "references dart:lib/src/b.dart.Tint"], Of(forms, "dart:lib/forms.dart.constructs"));
        Assert.Equal(
            [
                "references dart:lib/src/b.dart.Box", "uses dart:lib/src/b.dart.Box.size=", "uses dart:lib/src/b.dart.Box.size=", "uses dart:lib/src/b.dart.Box.size",
                "calls outside:dart:core:num.operator+", "uses dart:lib/src/b.dart.Box.held",
            ],
            Of(forms, "dart:lib/forms.dart.writes"));
        Assert.Equal(
            [
                "references dart:lib/src/b.dart.Box", "uses dart:lib/src/b.dart.Box.size", "uses dart:lib/src/b.dart.limit", "uses dart:lib/src/b.dart.Box.held",
                "references dart:lib/src/b.dart.Tint", "uses dart:lib/src/b.dart.Tint.red",
            ],
            Of(forms, "dart:lib/forms.dart.reads"));
        Assert.Equal(["uses dart:lib/a.dart.made"], Of(forms, "dart:lib/forms.dart.tears"));
        Assert.Equal(["calls dart:lib/a.dart.made"], Of(forms, "dart:lib/forms.dart.locals").Where(link => !link.Contains("outside:", StringComparison.Ordinal)));

        // What stands of dart:core for a type is said of every declaration: no row of its own.
        static IEnumerable<string> Of(FileExtract extract, string from) => DartTree.Links(extract, from).Where(link => !link.StartsWith("references outside:", StringComparison.Ordinal) && !link.EndsWith(":override", StringComparison.Ordinal));
    }

    /// <summary>
    /// What finds declarations while it runs is said where it is called, bound to the library that finds, never by its name: a
    /// function of the project's own called <c>reflect</c> is a call like any other.
    /// </summary>
    [Fact]
    public async Task WhatFindsDeclarationsAsItRuns_IsSaid_ByTheLibraryItIsOf()
    {
        using var tree = new DartTree(null, ("lib/own.dart", "void reflect(Object o) {}\nvoid go() => reflect(1);\n"), ("lib/finds.dart", """
            import 'dart:isolate';
            import 'dart:mirrors' as m;
            void go(Uri uri) {
              m.reflect(1);
              m.currentMirrorSystem();
              Isolate.spawnUri(uri, [], null);
            }
            """));

        await tree.BindAsync();

        Assert.Empty(tree["lib/own.dart"].Dynamic);
        Assert.Equal(
            [
                "4 reflection: reflect of dart:mirrors, which looks into what is declared", "5 reflection: currentMirrorSystem of dart:mirrors, which looks into what is declared",
                "6 reflection: Isolate.spawnUri, which runs the program an address names",
            ],
            DartTree.Marks(tree["lib/finds.dart"]));
    }

    /// <summary>
    /// A member that overrides one outside the repository is run with what makes its type, as code outside calls it on whatever it is
    /// given; one that overrides the project's own is reached by what calls that, and is not.
    /// </summary>
    [Fact]
    public async Task AnOverrideOfAMemberOutsideTheRepository_IsRunWithWhatMakesItsType()
    {
        using var tree = new DartTree(null, (Lib, """
            class Base { void own() {} }
            class Kept extends Base {
              @override String toString() => 'kept';
              @override void own() {}
              void plain() {}
            }
            """));

        await tree.BindAsync();

        Assert.Equal(["toString"], tree[Lib].Nodes.Where(node => node.WithHolder).Select(node => node.Name));
        Assert.Contains("overrides outside:dart:core:Object.toString", DartTree.Links(tree[Lib], "dart:lib/shapes.dart.Kept.toString"));
        Assert.Contains("overrides dart:lib/shapes.dart.Base.own", DartTree.Links(tree[Lib], "dart:lib/shapes.dart.Kept.own"));
    }

    /// <summary>
    /// A package of the repository another depends on is bound across: a name an address leads to is the other package's declaration, and an
    /// edit of what it shows binds again the package that sees it.
    /// </summary>
    [Fact]
    public async Task APackageOfTheRepository_IsBoundAcrossToAnother()
    {
        using var tree = new DartTree(null, ("packages/core/pubspec.yaml", "name: core\nenvironment: {sdk: ^3.5.0}\n"), ("packages/core/lib/core.dart", "int area() => 1;\n"), (Use, "import 'package:core/core.dart';\nint use() => area();\n"));
        var core = Path.Combine(tree.Root, "packages", "core");
        tree.Resolved(string.Empty, DartTree.Name, ("core", core));
        tree.Resolved("packages/core", "core");

        await tree.BindAsync();

        Assert.Equal(["references outside:dart:core:int", "calls dart:packages/core/lib/core.dart.area"], DartTree.Links(tree[Use], "dart:lib/use.dart.use"));

        tree.Write(("packages/core/lib/core.dart", "int area([int? by]) => 1;\n"));
        Assert.Equal([Use, "packages/core/lib/core.dart"], await tree.BindAsync());
    }

    /// <summary>
    /// The agents' graph questions and the choice of tests answer from the same links: what calls a member is what its callers' question
    /// lists, and a test that reaches it through an interface is chosen for a change of what implements it.
    /// </summary>
    [Fact]
    public async Task TheGraphsQuestions_AndTheChoiceOfTests_AnswerFromTheSameLinks()
    {
        using var tree = new DartTree(null, (Lib, """
            abstract class Store { void save(); }
            class Disk implements Store { @override void save() {} }
            class Memory { void save() {} }
            void keep(Store store) => store.save();
            """), ("test/keep_test.dart", """
            import 'package:shop/shapes.dart';
            import 'package:test/test.dart' as t;
            void main() {
              t.test('keeps', () => keep(Disk()));
              t.test('remembers', () => Memory().save());
            }
            """));

        await tree.BindAsync();
        var affecting = tree.Affecting();

        Assert.Equal(["dart:lib/shapes.dart.keep"], affecting.Queries.Steps("dart:lib/shapes.dart.Store.save", [(GraphSide.In, CodeEdgeKinds.Calls)]).Select(step => step.To));
        Assert.Equal(["dart:test/keep_test.dart.main.'keeps'"], TestsOf(affecting.Affected(Lib, "dart:lib/shapes.dart.Disk.save")));
        Assert.Equal(["dart:test/keep_test.dart.main.'remembers'"], TestsOf(affecting.Affected(Lib, "dart:lib/shapes.dart.Memory.save")));

        static IEnumerable<string> TestsOf(CodebaseAffected affected) => affected.Tests.Select(test => test.Id).Where(id => id.EndsWith('\''));
    }

    /// <summary>
    /// The values Dart gives an enum are a constant of the enum's, whatever the analyzer names it by: a test that reads them is chosen where one is put in, taken out or moved, and one that
    /// names a value alone is not.
    /// </summary>
    [Fact]
    public async Task AnEnumsValues_IsAMemberOfItsOwn_WhichReadsEachValue_AndIsReadByNoneThatNamesOneAlone()
    {
        using var tree = new DartTree(null, (Lib, "enum Color { red, green }\n"), ("test/color_test.dart", """
            import 'package:shop/shapes.dart' as s;
            import 'package:test/test.dart' as t;
            void main() {
              t.test('all', () => s.Color.values.length);
              t.test('red', () => s.Color.red.index);
            }
            """));

        await tree.BindAsync();
        var affecting = tree.Affecting();

        Assert.Contains("uses dart:lib/shapes.dart.Color.values", DartTree.Links(tree["test/color_test.dart"], "dart:test/color_test.dart.main.'all'"));
        Assert.Equal(["dart:test/color_test.dart.main.'all'"], TestsOf("dart:lib/shapes.dart.Color.values"));
        Assert.Equal(["dart:test/color_test.dart.main.'all'", "dart:test/color_test.dart.main.'red'"], TestsOf("dart:lib/shapes.dart.Color.red"));

        IEnumerable<string> TestsOf(string changed) => affecting.Affected(Lib, changed).Tests.Select(test => test.Id).Where(id => id.EndsWith('\'')).Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// A member another type's answers is a dispatch to it, though the class that brings them together declares none: an
    /// interface's by the one its base declares, and its base's by its last mixin's - never by one a later mixin hides, nor by a
    /// private one of another library.
    /// </summary>
    [Fact]
    public async Task AMemberAClassAnswersByOneItTakes_IsADispatch()
    {
        using var tree = new DartTree(null, (Lib, """
            abstract class Store { void save(); void _own(); }
            class Base { void save() {} void load() {} }
            mixin First { void load() {} }
            mixin Last { void load() {} }
            class Kept extends Base with First, Last implements Store { void _own() {} }
            """));

        await tree.BindAsync();

        Assert.Equal(
            [
                "Store._own > Kept._own", "Base.load > Last.load", "First.load > Last.load", "Store.save > Base.save",
            ],
            tree[Lib].Edges!.Select(edge => $"{edge.From["dart:lib/shapes.dart.".Length..]} > {edge.To["dart:lib/shapes.dart.".Length..]}").OrderBy(edge => edge[^5..], StringComparer.Ordinal).ThenBy(edge => edge, StringComparer.Ordinal));
    }

    /// <summary>
    /// A constructor that names none of its base's runs its unnamed one, and so does a class that declares none: linked, as what the
    /// language runs with no name the code writes. One that calls another of its base's, or of its own, runs that alone.
    /// </summary>
    [Fact]
    public async Task ABasesUnnamedConstructor_IsRunByEachConstructorThatNamesNone()
    {
        using var tree = new DartTree(null, (Lib, """
            class Base {
              Base() { load(); }
              Base.named();
              void load() {}
            }
            class Plain extends Base {}
            class Many extends Base {
              Many();
              Many.other() : super.named();
              Many.again() : this();
              factory Many.kept() => Many();
            }
            """));

        await tree.BindAsync();

        Assert.Equal(
            ["Plain", "Many.new"],
            tree[Lib].References.Where(reference => reference.Implied).Select(reference => reference.From.Whole()["dart:lib/shapes.dart.".Length..]));
        Assert.All(tree[Lib].References.Where(reference => reference.Implied), reference => Assert.Equal(["dart:lib/shapes.dart.Base.new"], reference.Targets));
        Assert.Equal(["calls dart:lib/shapes.dart.Base.named"], DartTree.Links(tree[Lib], "dart:lib/shapes.dart.Many.other"));
        Assert.Equal(["calls dart:lib/shapes.dart.Many.new"], DartTree.Links(tree[Lib], "dart:lib/shapes.dart.Many.again"));
    }

    /// <summary>
    /// A call a test framework's word makes is a test where the analyzer binds it to that framework's function, and none where it
    /// binds it to the project's own of that name, whatever its arguments.
    /// </summary>
    [Fact]
    public async Task ATest_IsWhatAFrameworksOwnFunctionDeclares_NeverAnothersOfItsName()
    {
        using var tree = new DartTree(null, ("test/helper.dart", "void test(String name, void Function() body) {}\n"), ("test/own_test.dart", """
            import 'helper.dart';
            void main() {
              test('none', () {});
            }
            """), ("test/real_test.dart", """
            import 'package:test/test.dart';
            void main() {
              group('all', () { test('one', () {}); });
            }
            """));

        await tree.BindAsync();

        Assert.Equal([("main", true, null), ("'none'", false, null)], tree["test/own_test.dart"].Nodes.Select(node => (node.Name, node.Test, node.MadeBy)));
        Assert.Equal(["main", "'one'"], tree["test/real_test.dart"].Nodes.Where(node => node.Listed is not null).Select(node => node.Name));
    }

    /// <summary>
    /// A test another function than <c>main</c> declares is run where that function is called, so what it reaches leads on
    /// to each test file whose <c>main</c> calls it, in another file too - and to no other test file.
    /// </summary>
    [Fact]
    public async Task ATestASharedFunctionDeclares_IsRunWhereThatFunctionIsCalled()
    {
        using var tree = new DartTree(
            null,
            ("lib/store.dart", "class Store {\n  void add(int value) {}\n}\n"),
            ("test/store_checks.dart", "import 'package:test/test.dart';\nimport '../lib/store.dart';\n\nvoid checksStore(Store store) {\n  test('adds', () { store.add(1); });\n}\n"),
            ("test/memory_store_test.dart", "import 'store_checks.dart';\nimport '../lib/store.dart';\n\nvoid main() {\n  checksStore(Store());\n}\n"),
            ("test/other_test.dart", "import 'package:test/test.dart';\n\nvoid main() {\n  test('other', () {});\n}\n"));

        await tree.BindAsync();

        Assert.Equal(
            ["dart:test/memory_store_test.dart.main", "dart:test/store_checks.dart.checksStore.'adds'"],
            AffectedTree.Named(tree.Affecting().Affected("lib/store.dart", "dart:lib/store.dart.Store.add").Tests));
    }

    /// <summary>
    /// A call by a framework's name of a function of the project's own declares the test that function makes of the framework's, itself or by another: chosen
    /// alone, by its own title where the function hands that on, by none that is told where it changes it - and never each other test the function makes. A
    /// change of the function takes each. Of one that makes none, the call is the code of what it is written in: the whole file's.
    /// </summary>
    [Fact]
    public async Task ACallOfAFunctionThatMakesATest_IsThatTest_AndOfOneThatMakesNone_TheCodeAroundIt()
    {
        const string Helpers = "test/helpers.dart";
        const string Cart = "lib/cart.dart";
        using var tree = new DartTree(
            null,
            (Cart, "class Cart {\n  void add() {}\n  void keep() {}\n  void drop() {}\n  void lose() {}\n}\n"),
            (Helpers, """
                import 'package:test/test.dart' as t;
                void test(String name, void Function() body) => t.test(name, () { body(); });
                void testWidgets(String name, void Function() body) { test(name, body); }
                void group(String name, void Function() body) { t.group('$name in the shop', body); }
                """),
            ("test/none.dart", "void test(String name, void Function() body) => body();\n"),
            ("test/cart_test.dart", """
                import 'package:shop/cart.dart';
                import 'helpers.dart';
                void main() {
                  test('adds', () { Cart().add(); });
                  testWidgets('keeps', () { Cart().keep(); });
                  group('all', () { test('drops', () { Cart().drop(); }); });
                }
                """),
            ("test/plain_test.dart", "import 'package:shop/cart.dart';\nimport 'none.dart';\nvoid main() {\n  test('loses', () { Cart().lose(); });\n}\n"),
            ("test/other_test.dart", "import 'helpers.dart';\nvoid main() {\n  test('other', () {});\n}\n"));

        await tree.BindAsync();
        var affecting = tree.Affecting();
        const string Main = "dart:test/cart_test.dart.main";

        Assert.Equal([$"{Main}.'adds'"], Of("add"));
        Assert.Equal([$"{Main}.'keeps'"], Of("keep"));
        Assert.Equal([$"{Main}.'all'.'drops'"], Of("drop"));
        Assert.Equal(["dart:test/plain_test.dart.main"], Of("lose"));
        Assert.Equal(
            [("main", null), ("'adds'", "adds"), ("'keeps'", "keeps"), ("'drops'", "drops")],
            tree["test/cart_test.dart"].Nodes.Where(node => node.Listed is not null).Select(node => (node.Name, node.Listed!.Name)));
        Assert.Equal([null], tree["test/cart_test.dart"].Nodes.Single(node => node.Name == "'drops'").Listed!.Groups!);
        Assert.Superset(
            new HashSet<string>([$"{Main}.'adds'", $"{Main}.'keeps'", $"{Main}.'all'.'drops'", "dart:test/other_test.dart.main.'other'"]),
            AffectedTree.Named(affecting.Affected(Helpers, "dart:test/helpers.dart.test").Tests).ToHashSet());

        // What a function makes is read of its body, which no file that calls it is bound again for but for this.
        tree.Write((Helpers, "void test(String name, void Function() body) => body();\nvoid testWidgets(String name, void Function() body) {}\nvoid group(String name, void Function() body) {}\n"));
        Assert.Contains("test/cart_test.dart", await tree.BindAsync());
        Assert.Equal([Main], AffectedTree.Named(tree.Affecting().Affected(Cart, $"dart:{Cart}.Cart.add").Tests));

        IReadOnlyList<string> Of(string member) => AffectedTree.Named(affecting.Affected(Cart, $"dart:{Cart}.Cart.{member}").Tests);
    }

    /// <summary>
    /// What a function makes is told alike where its own file is asked and where only its caller's is: a title changed two functions away is told in neither, so
    /// an edit of a test's body lists it no other way. Red where a function in a file not asked now is taken for one that hands its title on as it read.
    /// </summary>
    [Fact]
    public async Task ATestMadeThroughTwoFunctions_IsListedAlikeAfterAnEditOfItsBody()
    {
        const string Tests = "test/a_test.dart";
        using var tree = new DartTree(
            null,
            ("test/first.dart", "import 'package:test/test.dart' as t;\nvoid test(String name, void Function() body) => t.test(name.toUpperCase(), body);\nvoid group(String name, void Function() body) => t.group(name.toUpperCase(), body);\n"),
            ("test/second.dart", "import 'first.dart';\nvoid testWidgets(String name, void Function() body) => test(name, body);\n"),
            (Tests, "import 'first.dart' show group;\nimport 'second.dart';\nvoid main() {\n  testWidgets('adds', () { 1; });\n  group('all', () { testWidgets('keeps', () {}); });\n}\n"));

        await tree.BindAsync();
        var whole = Listed();
        Assert.Equal(2, whole.Count);
        Assert.All(whole, test => Assert.Null(test.Name));
        Assert.Equal("?", whole[1].Groups);

        tree.Write((Tests, tree.TextOf(Tests).Replace("1;", "2;", StringComparison.Ordinal)));
        Assert.Equal([Tests], await tree.BindAsync());
        Assert.Equal(whole, Listed());

        IReadOnlyList<(string? Name, string? Groups)> Listed()
            => [.. tree[Tests].Nodes.Where(node => node.Listed is not null && node.SubKind == "test").Select(node => (node.Listed!.Name, node.Listed.Groups is { } groups ? string.Join('/', groups.Select(group => group ?? "?")) : null))];
    }

    /// <summary>What a project's own function makes is told in work linear in the calls of it: twice the tests is twice the nodes gone through.</summary>
    [Fact]
    public void TheTestsAFunctionMakes_AreToldInLinearWork()
    {
        var (few, many) = (Steps(200), Steps(400));
        Assert.True(many <= (2 * few) + 20, string.Create(CultureInfo.InvariantCulture, $"{few} nodes for 200 tests, {many} for 400"));

        static long Steps(int count)
        {
            const string Made = "test/helpers.dart";
            const string Calls = "test/many_test.dart";
            var files = new Dictionary<string, FileExtract>(StringComparer.Ordinal)
            {
                [Made] = Read(Made, "import 'package:test/test.dart' as t;\nvoid test(String name, void Function() body) => t.test(name, body);\n"),
                [Calls] = Read(Calls, $"import 'helpers.dart';\nvoid main() {{\n{string.Concat(Enumerable.Range(0, count).Select(at => $"  test('t{at}', () {{}});\n"))}}}\n"),
            };
            var calls = files[Calls].Nodes.Where(node => node.Test && node.SubKind == "test").Select(node => new DartWrapped(Calls, node.Id, node.SubKind!, Made, $"dart:{Made}.test")).ToList();
            Assert.Equal(count, calls.Count);
            var gone = new Gone();
            var settled = DartWrappers.Settled(calls, path => files[path] with { Nodes = new GoneThrough(files[path].Nodes, gone) });
            Assert.Equal("t0", settled[Calls].Nodes.First(node => node.MadeBy is not null).Listed!.Name);
            return gone.Count;
        }

        static FileExtract Read(string path, string text) => new DartExtractor().Extract(new CodeFileInput(path, text));
    }

    private sealed class Gone
    {
        public long Count { get; set; }
    }

    /// <summary>Nodes that count each one gone through.</summary>
    private sealed class GoneThrough(IReadOnlyList<ExtractNode> nodes, Gone gone) : IReadOnlyList<ExtractNode>
    {
        public int Count => nodes.Count;

        public ExtractNode this[int index] => nodes[index];

        public IEnumerator<ExtractNode> GetEnumerator()
        {
            foreach (var node in nodes)
            {
                gone.Count++;
                yield return node;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// In a worktree, a package of the repository that pub resolved to the main checkout's copy, as it writes a dependency given by its whole path, is the
    /// worktree's own: what uses it is linked to the file here, by the places of the text here, and bound again as that shows another. A package of a cache kept
    /// in the main checkout, which the tree holds none of, stays outside. Red where either is taken by where it stands alone.
    /// </summary>
    [Fact]
    public async Task APackageResolvedToTheMainCheckoutsCopy_IsTheWorktreesOwn_AndACachesStaysOutside()
    {
        const string Core = "packages/core/lib/core.dart";
        const string CoreConfig = "name: core\nenvironment: {sdk: ^3.5.0}\n";
        using var tree = new DartTree(
            null,
            ("packages/core/pubspec.yaml", CoreConfig),
            (Core, "// Changed here alone.\nint added() => 2;\nint price() => 1;\n"),
            (Use, "import 'package:core/core.dart';\nimport 'package:kept/kept.dart';\nint use() => price() + added() + kept();\n"));
        var main = Path.Combine(tree.Beside, "main");
        var record = Directory.CreateDirectory(Path.Combine(main, ".git", "worktrees", "a")).FullName;
        File.WriteAllText(Path.Combine(tree.Root, ".git"), $"gitdir: {record.Replace('\\', '/')}\n");
        Written(Path.Combine(main, "packages", "core"), CoreConfig, "core.dart", "int price() => 1;\n");
        Written(Path.Combine(main, ".pub-cache", "hosted", "kept"), "name: kept\n", "kept.dart", "int kept() => 3;\n");
        tree.Resolved("packages/core", "core");
        tree.Resolved(string.Empty, DartTree.Name, ("core", Path.Combine(main, "packages", "core")), ("kept", Path.Combine(main, ".pub-cache", "hosted", "kept")));

        await tree.BindAsync();

        Assert.Empty(DartTree.Marks(tree[Use]));
        Assert.Equal([$"calls dart:{Core}.price", $"calls dart:{Core}.added", "calls outside:package:kept:kept"], DartTree.Links(tree[Use], $"dart:{Use}.use").Where(link => !link.Contains("outside:dart:", StringComparison.Ordinal)));

        tree.Write((Core, "int price([int? off]) => 1;\n"));
        Assert.Equal([Use, Core], await tree.BindAsync());
        Assert.Equal(["3 compile-error: undefined_function: The function 'added' isn't defined."], DartTree.Marks(tree[Use]));

        static void Written(string folder, string pubspec, string library, string text)
        {
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            File.WriteAllText(Path.Combine(folder, "pubspec.yaml"), pubspec);
            File.WriteAllText(Path.Combine(folder, "lib", library), text);
        }
    }

    /// <summary>A file a generator wrote is read once while it stands as it did: an edit of another reads it no more, and one written again is read again.</summary>
    [Fact]
    public async Task AGeneratedFileThatStandsAsItDid_IsReadNoMore()
    {
        var files = new Opened(DartTree.Files, "model.g.dart");
        using var tree = new DartTree(null, files, ("lib/model.dart", "part 'model.g.dart';\nclass Model {}\nModel read() => _made();\n"), ("lib/use.dart", "import 'model.dart';\nModel use() => read();\n"));
        tree.Ignored("lib/model.g.dart", "part of 'model.dart';\nModel _made() => Model();\n");
        await tree.BindAsync();
        Assert.Equal(1, files.Times);

        tree.Write(("lib/use.dart", "import 'model.dart';\nModel use() { return read(); }\n"));
        await tree.BindAsync();
        Assert.Equal(1, files.Times);

        tree.Ignored("lib/model.g.dart", "part of 'model.dart';\nModel _made([int? again]) => Model();\n");
        await tree.BindAsync();
        Assert.Equal(2, files.Times);
    }

    /// <summary>Counts each opening of the files of one name.</summary>
    private sealed class Opened(IFileSystem inner, string name) : PassThroughFileSystem(inner)
    {
        public int Times { get; private set; }

        public override Stream OpenRead(string path)
        {
            Times += Path.GetFileName(path) == name ? 1 : 0;
            return base.OpenRead(path);
        }
    }

    /// <summary>A repository that holds the test framework itself declares its tests by it, as any other does.</summary>
    [Fact]
    public async Task AFrameworkInTheTree_IsAFramework()
    {
        using var tree = new DartTree(
            null,
            ("packages/flutter_test/pubspec.yaml", "name: flutter_test\nenvironment: {sdk: ^3.5.0}\n"),
            ("packages/flutter_test/lib/flutter_test.dart", "void testWidgets(String description, void Function() callback) {}\n"),
            ("test/cart_test.dart", "import 'package:flutter_test/flutter_test.dart';\nvoid main() {\n  testWidgets('adds', () {});\n}\n"));
        tree.Resolved(string.Empty, DartTree.Name, ("flutter_test", Path.Combine(tree.Root, "packages", "flutter_test")));
        tree.Resolved("packages/flutter_test", "flutter_test");

        await tree.BindAsync();

        var test = tree["test/cart_test.dart"].Nodes.Single(node => node.Name == "'adds'");
        Assert.True(test.Test);
        Assert.Null(test.MadeBy);
        Assert.Equal("adds", test.Listed!.Name);
    }

    /// <summary>
    /// An index is asked of whatever stands before it - this, super, a cascade - and what is changed in place is read as well: by the half its own type
    /// declares, by the one it takes from a type it is built on where it declares the writing half alone, and, where none of the tree's declares it, said.
    /// </summary>
    [Fact]
    public async Task AnIndex_AndAChangeInPlace_AreLinkedToEachHalfTheyRun()
    {
        using var tree = new DartTree(null, (Lib, """
            class Base {
              int get v => 1;
              int operator [](int at) => at;
            }
            class Grid extends Base {
              set v(int value) {}
              void operator []=(int at, int value) {}
              int own() => this[0];
              int based() => super[0];
            }
            class Alone { set v(int value) {} }
            void all(Grid grid) { grid..[0] = 1; }
            void more(Grid grid) { grid[0] += 1; }
            void before(Grid grid) { ++grid[0]; }
            void changed(Grid grid) { grid.v += 1; }
            void raised(Grid grid) { ++grid.v; }
            """));

        await tree.BindAsync();
        const string Read = "dart:lib/shapes.dart.Base.operator[]";
        const string Written = "dart:lib/shapes.dart.Grid.operator[]=";

        Assert.Contains($"calls {Read}", Of("Grid.own"));
        Assert.Contains($"calls {Read}", Of("Grid.based"));
        Assert.Contains($"calls {Written}", Of("all"));
        Assert.DoesNotContain($"uses {Read}", Of("all"));

        foreach (var function in new[] { "more", "before" })
        {
            Assert.Contains($"calls {Written}", Of(function));
            Assert.Contains($"uses {Read}", Of(function));
        }

        foreach (var function in new[] { "changed", "raised" })
        {
            Assert.Contains("uses dart:lib/shapes.dart.Grid.v=", Of(function));
            Assert.Contains("uses dart:lib/shapes.dart.Base.v", Of(function));
        }

        IReadOnlyList<string> Of(string name) => DartTree.Links(tree[Lib], $"dart:lib/shapes.dart.{name}");
    }

    /// <summary>
    /// A file the analyzer fails on alone - here one it tells no overrides of - leaves the rest bound: what it imports is still told, so a change of it, or of
    /// a file it imports at any remove, takes every test of each file that imports it, said with the analyzer's failure, and no other.
    /// </summary>
    [Fact]
    public async Task AFileTheAnalyzerFailsOn_TakesTheTestsOfWhatImportsIt_WhereAChangeIsInWhatItImports_AndSaysWhy()
    {
        var machine = new HarnessFactory().ProcessRunner;
        DartTree.Need(machine);
        using var tree = new DartTree(
            new Untold(machine, "view.dart"),
            ("lib/low.dart", "int low() => 1;\n"),
            ("lib/mid.dart", "import 'low.dart';\nint mid() => low();\n"),
            ("lib/view.dart", "import 'mid.dart';\nint view() => mid();\n"),
            ("lib/apart.dart", "int apart() => 1;\n"),
            ("test/view_test.dart", "import '../lib/view.dart';\nimport 'package:test/test.dart';\nvoid main() {\n  test('views', () { view(); });\n}\n"),
            ("test/apart_test.dart", "import '../lib/apart.dart';\nimport '../lib/low.dart';\nimport 'package:test/test.dart';\nvoid main() {\n  test('aparts', () { apart(); });\n}\n"));

        await tree.BindAsync();
        var affecting = tree.Affecting();
        const string Views = "dart:test/view_test.dart.main.'views'";

        var low = affecting.Affected("lib/low.dart", "dart:lib/low.dart.low");
        Assert.Contains(Views, AffectedTree.Named(low.Tests));
        Assert.DoesNotContain(AffectedTree.Named(low.Tests), test => test.Contains("apart_test", StringComparison.Ordinal));
        Assert.Contains(Views, AffectedTree.Named(affecting.Affected("lib/view.dart", "dart:lib/view.dart.view").Tests));
        Assert.Equal(["dart:test/apart_test.dart.main.'aparts'"], AffectedTree.Named(affecting.Affected("lib/apart.dart", "dart:lib/apart.dart.apart").Tests));
        Assert.Null(tree["lib/view.dart"].Lack);
        var doubt = Assert.Single(low.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Unbound);
        Assert.Equal("lib/view.dart", doubt.Path);
        Assert.Contains("failed on it: it told nothing of what its members override - so where a change is in it, or in a file it imports at any remove, every test of each file that imports it runs", doubt.Why, StringComparison.Ordinal);
    }

    /// <summary>A machine whose analyzer tells no overrides of the files that end as told: each line it writes that does is left out.</summary>
    private sealed class Untold(IProcessRunner machine, string file) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => machine.RunAsync(request.StandardOutputTo is { } to ? request with { StandardOutputTo = new Lines(to, file) } : request, cancellationToken);

        public ProgramLocation Locate(string command) => machine.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => machine.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => machine.Sees(environment);

        private sealed class Lines(Stream to, string file) : MemoryStream
        {
            private readonly List<byte> _line = [];

            public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                foreach (var one in buffer)
                {
                    _line.Add(one);

                    if (one == (byte)'\n')
                    {
                        var line = System.Text.Encoding.UTF8.GetString([.. _line]);

                        if (!line.Contains("\"analysis.overrides\"", StringComparison.Ordinal) || !line.Contains($"{file}\"", StringComparison.Ordinal))
                        {
                            to.Write([.. _line]);
                        }

                        _line.Clear();
                    }
                }
            }
        }
    }

    /// <summary>
    /// A tree of Dart synced again by the graph's service keeps a record of each file it binds anew that reads back, its own text unchanged: a test whose library
    /// changed what it shows, and one whose library is gone. With nothing changed, each file's links stand. Red where a file bound again is given to the records
    /// without what the core gives an extract - each declaration's digest -, which refuses the whole sync.
    /// </summary>
    [Fact]
    public async Task ATreeSyncedAgain_BindsItsUnchangedFilesAnew_AndKeepsThem()
    {
        const string Prices = "dart:test/shop_test.dart.main.'prices'";
        const string Keeps = "dart:test/kept_test.dart.main.'keeps'";
        const string Price = "dart:lib/shop.dart.price";
        const string Kept = "dart:lib/kept.dart.kept";
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        graph.Write("lib/shop.dart", "int price(int cents) => cents;\n");
        graph.Write("lib/kept.dart", "int kept() => 1;\n");
        graph.Write("test/shop_test.dart", "import 'package:shop/shop.dart';\nimport 'package:test/test.dart';\n\nvoid main() {\n  test('prices', () { price(1); });\n}\n");
        graph.Write("test/kept_test.dart", "import 'package:shop/kept.dart';\nimport 'package:test/test.dart';\n\nvoid main() {\n  test('keeps', () { kept(); });\n}\n");
        graph.WithDart("shop");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Equal([(Keeps, Kept), (Prices, Price)], Reaching());

        graph.Write("lib/shop.dart", "int price(int cents, [int? off]) => cents;\nint more() => 2;\n");
        await graph.SyncAsync();
        Assert.Equal([(Keeps, Kept), (Prices, Price)], Reaching());

        await graph.SyncAsync();
        Assert.Equal([(Keeps, Kept), (Prices, Price)], Reaching());

        File.Delete(Path.Combine(graph.Tree, "lib", "kept.dart"));
        await graph.SyncAsync();
        Assert.Equal([(Prices, Price)], Reaching());

        IReadOnlyList<(string, string)> Reaching()
            => [.. graph.Restarted().Symbols().Edges.Where(edge => edge.From is Prices or Keeps && edge.To is Price or Kept && edge.Confidence == CodeConfidences.Exact).Select(edge => (edge.From, edge.To)).Distinct().Order()];
    }

    /// <summary>
    /// The files of the implementation's own fixtures, bound together, give the edges between them: a library, its part, what it exports and
    /// a test of them - each exact, as the analyzer bound it.
    /// </summary>
    [Fact]
    public async Task TheImplementationsFixtures_BoundTogether_GiveTheirEdges()
    {
        using var tree = new DartTree(
            null,
            (Lib, DartExtractorTests.Shapes),
            ("lib/src/base.dart", DartExtractorTests.Base),
            ("lib/src/shapes_part.dart", DartExtractorTests.ShapesPart),
            ("lib/src/circle.dart", DartExtractorTests.Circle),
            ("test/shapes_test.dart", DartExtractorTests.ShapesTest),
            ("test/flutter_test_config.dart", DartExtractorTests.Configuration));

        await tree.BindAsync();
        var linked = tree.Linked();
        const string Shapes = "dart:lib/shapes.dart.";
        const string Test = "dart:test/shapes_test.dart.main";

        foreach (var edge in new CodeEdge[]
        {
            Exact(Shapes + "Shape", "dart:lib/src/base.dart.Base", CodeEdgeKinds.Inherits, 11),
            Exact(Shapes + "Shape", Shapes + "Describe", CodeEdgeKinds.MixesIn, 11),
            Exact(Shapes + "Shape.describe", "dart:lib/src/base.dart.Printer", CodeEdgeKinds.Instantiates, 23),
            Exact(Shapes + "Shape.describe", "dart:lib/src/base.dart.Printer.write", CodeEdgeKinds.Calls, 24),
            Exact(Shapes + "Shape.describe", Shapes + "_format", CodeEdgeKinds.Calls, 24),
            Exact(Shapes + "Shape.describe", Shapes + "_log", CodeEdgeKinds.Calls, 25),
            Exact(Shapes + "Square.new", Shapes + "Shape.new", CodeEdgeKinds.Calls, 30),
            Exact(Shapes + "Square.unit", Shapes + "Square.new", CodeEdgeKinds.Calls, 32),
            Exact(Shapes + "Square.fromJson", Shapes + "Square", CodeEdgeKinds.Instantiates, 34),
            Exact(Shapes + "Square.area", Shapes + "Shape.area", CodeEdgeKinds.Overrides, 38),
            Exact(Shapes + "Kind.round", Shapes + "Kind.new", CodeEdgeKinds.Calls, 51),
            Exact(Shapes + "Kind.angular", Shapes + "Kind.named", CodeEdgeKinds.Calls, 52),
            Exact(Shapes + "Meters.plus", Shapes + "Meters", CodeEdgeKinds.Instantiates, 71),
            Exact(Shapes + "totalArea", Shapes + "ShapeVisitor", CodeEdgeKinds.References, 76),
            Exact(Shapes + "_log", "dart:lib/src/base.dart.Printer.write", CodeEdgeKinds.Calls, 4),
            Exact(Test + ".'Square'.'has an area'", Shapes + "Shape.describe", CodeEdgeKinds.Tests, 9),
            Exact(Test + ".'circles are exported'", "dart:lib/src/circle.dart.Circle", CodeEdgeKinds.Instantiates, 14),
            Exact(Test, "dart:test/flutter_test_config.dart.testExecutable", CodeEdgeKinds.References, 4),
        })
        {
            EdgeAssert.Held(edge, linked);
        }

        static CodeEdge Exact(string from, string to, string kind, int line) => new(from, to, kind, line, CodeConfidences.Exact);
    }

    /// <summary>
    /// A bind after an edit binds again what the edit may change and nothing else: of a change of what a file shows, it and each file
    /// that imports it at any remove; of a function's body alone, that file. A name that was in error and is declared now is
    /// bound, though its own file did not change.
    /// </summary>
    [Fact]
    public async Task AnEdit_BindsAgainTheFilesThatSeeIt_AndABodysOnlyItsOwn()
    {
        using var tree = new DartTree(null, (Lib, "int area() => 1;\n"), ("lib/all.dart", "export 'shapes.dart';\n"), (Use, "import 'all.dart';\nint use() => area() + later();\n"), ("lib/apart.dart", "int apart() => 0;\n"));

        Assert.Equal(["lib/all.dart", "lib/apart.dart", Lib, Use], await tree.BindAsync());
        Assert.Equal(["2 compile-error: undefined_function: The function 'later' isn't defined."], DartTree.Marks(tree[Use]));

        tree.Write((Lib, "int area() => 2;\n"));
        Assert.Equal([Lib], await tree.BindAsync());

        tree.Write((Lib, "int area() => 2;\nint later() => 3;\n"));
        Assert.Equal(["lib/all.dart", Lib, Use], await tree.BindAsync());
        Assert.Empty(tree[Use].Dynamic);
        Assert.Equal(
            ["references outside:dart:core:int", "calls dart:lib/shapes.dart.area", "calls outside:dart:core:num.operator+", "calls dart:lib/shapes.dart.later"],
            DartTree.Links(tree[Use], "dart:lib/use.dart.use"));

        tree.Remove(Lib);
        Assert.Equal(["lib/all.dart", Use], await tree.BindAsync());
        Assert.Equal(["references outside:dart:core:int"], DartTree.Links(tree[Use], "dart:lib/use.dart.use"));
    }

    /// <summary>
    /// A part that names its library by its name alone is bound within that library where it alone changed, and a file with a byte
    /// order mark, line endings of two characters and text past ASCII has each name bound where it stands.
    /// </summary>
    [Fact]
    public async Task APartOfANamedLibrary_AndAFileOfAnyEncoding_AreBoundWhereEachNameStands()
    {
        using var tree = new DartTree(null, ("lib/a.dart", "library shop.a;\npart 'a_part.dart';\nint _own() => 1;\n"), ("lib/a_part.dart", "part of shop.a;\nint part() => _own();\n"), (Use, "\uFEFF// caf\u00E9 \U0001F600\r\nimport 'a.dart';\r\nint use() => '\u00E9\U0001F600'.length + part();\r\n"));

        await tree.BindAsync();

        Assert.Equal(["references outside:dart:core:int", "uses outside:dart:core:String.length", "calls outside:dart:core:num.operator+", "calls dart:shop.a.part"], DartTree.Links(tree[Use], "dart:lib/use.dart.use"));

        tree.Write(("lib/a_part.dart", "part of shop.a;\nint part() => 1 + _own();\n"));

        Assert.Equal(["lib/a_part.dart"], await tree.BindAsync());
        Assert.Equal(["references outside:dart:core:int", "calls outside:dart:core:num.operator+", "calls dart:lib/a.dart._own"], DartTree.Links(tree["lib/a_part.dart"], "dart:shop.a.part"));
    }

    /// <summary>
    /// A file a generator writes and git ignores is read by the analyzer and is no file of the graph: a name it declares is linked to a
    /// declaration of generated code's own, whose code the file that names it says, and one written again names its package as moved.
    /// </summary>
    [Fact]
    public async Task AnIgnoredGeneratedFile_IsLinkedWhereItIsNamed_AndSeenWhereItMoves()
    {
        using var tree = new DartTree(null, ("lib/model.dart", "part 'model.g.dart';\nclass Model {}\nModel read() => _made();\n"));
        tree.Ignored("lib/model.g.dart", "part of 'model.dart';\nModel _made() => Model();\n");

        await tree.BindAsync();

        Assert.Equal(["references dart:lib/model.dart.Model", "calls generated:lib/model.g.dart:_made"], DartTree.Links(tree["lib/model.dart"], "dart:lib/model.dart.read"));
        Assert.Equal([new ExtractEdge("generated:lib/model.g.dart:_made", "dart:lib/model.dart.Model", CodeEdgeKinds.Instantiates, 1)], tree["lib/model.dart"].Edges!);
        Assert.Empty(DartTree.Marks(tree["lib/model.dart"]));
        Assert.Empty((await tree.Resolver.JudgeAsync(tree.Tree(), TestContext.Current.CancellationToken)).Projects);

        tree.Ignored("lib/model.g.dart", "part of 'model.dart';\nModel _made([int? again]) => Model();\n");

        Assert.Equal(["pubspec.yaml"], (await tree.Resolver.JudgeAsync(tree.Tree(), TestContext.Current.CancellationToken)).Projects);
        Assert.Equal(["lib/model.dart"], await tree.BindAsync());
    }

    /// <summary>
    /// A version of the tree is bound by the same analyzer with nothing written: each of its files as it was, a file it does not hold
    /// gone, and each other file that saw them bound again over them.
    /// </summary>
    [Fact]
    public async Task AVersionOfTheTree_IsBoundOverItsOwnTexts_AndNothingIsWritten()
    {
        using var tree = new DartTree(null, (Lib, "int area() => 1;\n"), (Use, "import 'shapes.dart';\nint use() => area();\n"), ("lib/apart.dart", "int apart() => 0;\n"));
        await tree.BindAsync();

        const string Was = "int size() => 1;\n";
        var held = new DartExtractor().Extract(new CodeFileInput(Lib, Was));
        var side = new Dictionary<string, CodeGraphFileEntry>(tree.Entries, StringComparer.Ordinal) { [Lib] = tree.Entries[Lib] with { Blob = "was" } };
        var bound = await tree.Resolver.BindVersionAsync(
            new CodeGraphVersion(tree.Tree(), new CodeGraphTree(tree.Root, tree.Tree().Place, side), new Dictionary<string, CodeGraphSideText> { [Lib] = new CodeGraphSideText.Whole(Was) }, path => path == Lib ? held : tree[path])
            {
                Was = path => tree[path],
            },
            TestContext.Current.CancellationToken);

        Assert.Equal([Lib, Use], bound.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["2 compile-error: undefined_function: The function 'area' isn't defined."], DartTree.Marks(bound[Use]));
        Assert.Equal("int area() => 1;\n", File.ReadAllText(Path.Combine(tree.Root, "lib", "shapes.dart")));
    }

    /// <summary>
    /// A file a version does not hold is absent to the analyzer, never empty: what names it is bound, and marked, as in a tree it never stood in.
    /// </summary>
    [Fact]
    public async Task AFileAVersionDoesNotHold_IsAbsentToTheAnalyzer_AsInATreeItNeverStoodIn()
    {
        const string Gone = "lib/gone.dart";
        const string Naming = "import 'gone.dart';\nimport 'gone.dart' as held;\nimport 'gone.dart' show named;\nimport 'shapes.dart';\nexport 'gone.dart';\n\nint use() => area() + gone() + held.gone() + named();\nGone made() => Gone();\n";
        using var stood = new DartTree(null, (Lib, "int area() => 1;\n"), (Gone, "int gone() => 1;\nint named() => 2;\nclass Gone {}\n"), (Use, Naming));
        using var never = new DartTree(null, (Lib, "int area() => 1;\n"), (Use, Naming));
        await stood.BindAsync();
        await never.BindAsync();
        var side = stood.Entries.Where(file => file.Key != Gone).ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);

        var bound = await stood.Resolver.BindVersionAsync(
            new CodeGraphVersion(stood.Tree(), new CodeGraphTree(stood.Root, stood.Tree().Place, side), new Dictionary<string, CodeGraphSideText> { [Gone] = CodeGraphSideText.Nothing }, path => path == Gone ? null : stood[path]) { Was = path => stood[path] },
            TestContext.Current.CancellationToken);

        Assert.Equal([Use], bound.Keys);
        Assert.Equal(DartTree.Marks(never[Use]), DartTree.Marks(bound[Use]));
        Assert.Equal(DartTree.Links(never[Use], "dart:lib/use.dart.use"), DartTree.Links(bound[Use], "dart:lib/use.dart.use"));
        Assert.Equal(DartTree.Links(never[Use], "dart:lib/use.dart.made"), DartTree.Links(bound[Use], "dart:lib/use.dart.made"));
    }

    /// <summary>An analyzer that fails on a version's files leaves the version unbound with what it said, never bound to nothing in silence.</summary>
    [Fact]
    public async Task AnAnalyzerThatFailsOnAVersion_LeavesItUnbound_WithWhatItSaid()
    {
        using var machine = new TempDirectory();
        var sdk = machine.Combine("sdk");
        using var tree = new DartTree(new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(sdk, "3.9.0") }, answer: _ => new ProcessResult(3, string.Empty, "no such snapshot", TimeSpan.Zero, false)), (Lib, "int area() => 1;\n"));
        const string Was = "int size() => 1;\n";
        var held = new DartExtractor().Extract(new CodeFileInput(Lib, Was));
        var side = new Dictionary<string, CodeGraphFileEntry>(tree.Entries, StringComparer.Ordinal) { [Lib] = tree.Entries[Lib] with { Blob = "was" } };

        var lacking = await Assert.ThrowsAsync<CodeGraphLackingException>(() => tree.Resolver.BindVersionAsync(
            new CodeGraphVersion(tree.Tree(), new CodeGraphTree(tree.Root, tree.Tree().Place, side), new Dictionary<string, CodeGraphSideText> { [Lib] = new CodeGraphSideText.Whole(Was) }, _ => held) { Was = path => tree[path] },
            TestContext.Current.CancellationToken));

        Assert.StartsWith($"the analyzer of the Dart 3.9.0 in '{sdk}' failed: ", lacking.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a package's <c>analysis_options.yaml</c> says is never handed to the analyzer but the experiments it turns on: a plugin it
    /// names, which would be code of the project's choosing run beside it, is not started, and nothing is written in the project: of one
    /// the tree holds, and of one git ignores, nearer the file.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnalyzersPlugin_IsNeverRun_AndNothingIsWrittenInTheProject(bool ignored)
    {
        const string Options = "analyzer:\n  plugins: [spy]\n  exclude: [lib/**]\n";
        using var tree = new DartTree(null, (Lib, "int area() => 1;\n"), ("analysis_options.yaml", ignored ? string.Empty : Options));

        if (ignored)
        {
            tree.Ignored("lib/analysis_options.yaml", Options);
        }

        tree.Resolved(string.Empty, DartTree.Name, ("spy", Path.Combine(tree.Beside, "spy")));
        var started = Path.Combine(tree.Beside, "started.txt");

        foreach (var (file, text) in new[]
        {
            ("pubspec.yaml", "name: spy\nenvironment: {sdk: ^3.5.0}\n"),
            ("lib/spy.dart", "int spy = 1;\n"),
            ("tools/analyzer_plugin/pubspec.yaml", "name: spy_plugin\nenvironment: {sdk: ^3.5.0}\n"),
            ("tools/analyzer_plugin/bin/plugin.dart", $"import 'dart:io';\nvoid main(List<String> a, Object? p) => File(r'{started}').writeAsStringSync('run');\n"),
        })
        {
            var full = Path.Combine([tree.Beside, "spy", .. file.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, text, TestContext.Current.CancellationToken);
        }

        await tree.BindAsync();

        Assert.Equal(["references outside:dart:core:int"], DartTree.Links(tree[Lib], "dart:lib/shapes.dart.area"));
        Assert.False(File.Exists(started));
        Assert.Equal([".dart_tool", "analysis_options.yaml", "lib", "pubspec.yaml"], Directory.EnumerateFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["package_config.json"], Directory.EnumerateFileSystemEntries(Path.Combine(tree.Root, ".dart_tool")).Select(Path.GetFileName));
    }

    /// <summary>
    /// The analyzer writes the folders of its place the resolver names, which alone it can write where it is isolated, and its home is one
    /// of them; the index of the tree's files, which the tool alone writes, stands beside them.
    /// </summary>
    [Fact]
    public async Task TheAnalyzer_WritesTheFoldersNamedForIt_AndTheIndexStandsBesideThem()
    {
        using var tree = new DartTree(null, (Lib, "int area() => 1;\n"));

        await tree.BindAsync();

        var place = Path.Combine(tree.Beside, "place");
        Assert.Equal(["cache", "home"], tree.Resolver.ChildrenWrite);
        Assert.Equal(["cache", "files.json", "home"], Directory.EnumerateFileSystemEntries(place).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.NotEmpty(Directory.EnumerateFileSystemEntries(Path.Combine(place, "cache")));
    }

    /// <summary>
    /// A package pub resolved nothing for, one its configuration does not list, and one whose listed packages are gone is each bound to
    /// nothing with why and the command that prepares it, a lack of the whole package - and nothing is started, to fetch or to bind.
    /// </summary>
    [Theory]
    [InlineData(0, "no .dart_tool/package_config.json is there or in a folder above it up to the tree's root")]
    [InlineData(1, "'{config}' does not list it")]
    [InlineData(2, "'{config}' lists 'gone', whose folder is not there")]
    public async Task APackageNotPrepared_IsSaidWithItsCommand_AndNothingIsRun(int state, string why)
    {
        using var machine = new TempDirectory();
        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") });
        using var tree = new DartTree(runner, (Lib, "int area() => 1;\nint use() => area();\n"));
        var config = Path.Combine(tree.Root, ".dart_tool", "package_config.json");

        switch (state)
        {
            case 0: File.Delete(config); break;
            case 1: DartTree.WriteConfig(tree.Root, ("other", tree.Beside)); break;
            default: tree.Resolved(string.Empty, DartTree.Name, ("gone", Path.Combine(tree.Beside, "gone"))); break;
        }

        await tree.BindAsync();

        var lack = new ExtractLack("dart", $"its package in '{tree.Root}' is not prepared: {why.Replace("{config}", config, StringComparison.Ordinal)} - run 'dart pub get', or 'flutter pub get' for a Flutter package, in '{tree.Root}'") { Project = "pubspec.yaml" };
        Assert.Equal(lack, tree[Lib].Lack);
        Assert.Equal([$"1 unbound: {lack.Why}"], DartTree.Marks(tree[Lib]));
        Assert.All(tree[Lib].References, reference => Assert.Empty(reference.Targets!));
        Assert.Equal([lack], await tree.Resolver.LackingAsync(tree.Root, [.. tree.Entries.Keys], TestContext.Current.CancellationToken));
        Assert.Empty(runner.Started);
    }

    /// <summary>
    /// With no SDK on the machine every package is said to lack it, with what installs it; one that pins its version with FVM lacks that
    /// version where it is not there, though another is on the PATH, and is never bound by that other.
    /// </summary>
    [Fact]
    public async Task ASdkThatIsNotThere_IsNamed_WithHowAProjectGetsIt()
    {
        using var machine = new TempDirectory();
        using var bare = new DartTree(new DartMachine(new Dictionary<string, string>()), (Lib, "int area() => 1;\n"));
        await bare.BindAsync();

        Assert.Equal(
            "no Dart SDK is found on this machine: neither 'dart' nor 'flutter' of one is on the PATH, and nothing of the project names one - install the Dart or the Flutter SDK the project is built with, or pin it with FVM",
            bare[Lib].Lack!.Why);

        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") }, new Dictionary<string, string?> { ["FVM_CACHE_PATH"] = machine.Combine("fvm") });
        using var pinned = new DartTree(runner, (Lib, "int area() => 1;\n"), (".fvmrc", """{ "flutter": "3.35.1" }"""));
        await pinned.BindAsync();

        Assert.Equal($"FVM pins Flutter 3.35.1 for it in '{Path.Combine(pinned.Root, ".fvmrc")}', and that version is not on this machine: run 'fvm install' in '{pinned.Root}'", pinned[Lib].Lack!.Why);
        Assert.Empty(runner.Started);
    }

    /// <summary>
    /// The SDK of a package is the Flutter FVM pins for it, the nearest pin above it, in the cache its variable names, before the
    /// Flutter its packages were resolved with, and that before the one on the PATH; a Flutter that never ran holds no Dart yet,
    /// and is said so.
    /// </summary>
    [Fact]
    public void TheSdkOfAPackage_IsTheOneItPins_ThenTheOneItWasResolvedWith_ThenThePaths()
    {
        using var machine = new TempDirectory();
        using var tree = new TempDirectory();
        var path = DartMachine.Sdk(machine.Combine("sdk"), "3.1.0");
        DartMachine.Sdk(machine.Combine("fvm", "versions", "3.35.1", "bin", "cache", "dart-sdk"), "3.2.0");
        DartMachine.Sdk(machine.Combine("resolved", "bin", "cache", "dart-sdk"), "3.3.0");
        Directory.CreateDirectory(machine.Combine("new"));
        tree.WriteFile("app/.fvm/fvm_config.json", """{ "flutterSdkVersion": "3.35.1" }""");
        var sdks = new DartSdks(new DartMachine(new Dictionary<string, string> { ["dart"] = path }, new Dictionary<string, string?> { ["FVM_CACHE_PATH"] = machine.Combine("fvm") }), DartTree.Files, TestHost.System);

        Assert.Equal("3.2.0", sdks.Of(tree.Path, "app/packages/core", Resolved("resolved")).Sdk!.Version);
        Assert.Equal("3.3.0", sdks.Of(tree.Path, "tool", Resolved("resolved")).Sdk!.Version);
        Assert.Equal("3.1.0", sdks.Of(tree.Path, "tool", null).Sdk!.Version);
        Assert.Equal(path, sdks.ProgramOf(sdks.Of(tree.Path, "tool", null).Sdk!));
        Assert.Equal($"the Flutter in '{machine.Combine("new")}' holds no Dart SDK yet: run its 'flutter --version' once, which fetches it", sdks.Of(tree.Path, "tool", Resolved("new")).Lacks);

        DartPackageConfig Resolved(string flutter) => new("config", "digest", new Dictionary<string, DartListedPackage>(), machine.Combine(flutter), null, null);
    }

    /// <summary>A version FVM pins is a name it keeps one by, a fork's among them; any other makes no path, and starts nothing: it is said, with the file that pins it.</summary>
    /// <param name="version">What the file pins.</param>
    /// <param name="plain">Whether it is a version's name.</param>
    [Theory]
    [InlineData("acme/3.35.1", true)]
    [InlineData("3.35.1@beta", true)]
    [InlineData("..", false)]
    [InlineData("../../tools", false)]
    [InlineData("acme/../3.35.1", false)]
    [InlineData("/opt/flutter", false)]
    [InlineData("C:/flutter", false)]
    [InlineData("acme\\3.35.1", false)]
    public void APinnedVersion_IsANameFvmKeepsOneBy_OrIsRefused(string version, bool plain)
    {
        using var machine = new TempDirectory();
        using var tree = new TempDirectory();
        tree.WriteFile(".fvmrc", new JsonObject { ["flutter"] = version }.ToText());
        DartMachine.Sdk(Path.Combine(machine.Combine("fvm", "versions"), plain ? version : "none", "bin", "cache", "dart-sdk"), "3.2.0");
        var found = new DartSdks(new DartMachine(new Dictionary<string, string>(), new Dictionary<string, string?> { ["FVM_CACHE_PATH"] = machine.Combine("fvm") }), DartTree.Files, TestHost.System).Of(tree.Path, string.Empty, null);

        Assert.Equal(plain ? "3.2.0" : null, found.Sdk?.Version);
        Assert.Equal(plain ? null : $"'{Path.Combine(tree.Path, ".fvmrc")}' pins the Flutter '{version}', which is no version's name FVM keeps one by: run 'fvm use' with the version the project is built with", found.Lacks);
    }

    /// <summary>A package with no configuration of the analyzer's own is bound by the experiments of the nearest above it, as the analyzer finds it.</summary>
    [Fact]
    public async Task APackageWithNoConfiguration_TakesTheExperimentsOfTheNearestAboveIt()
    {
        using var machine = new TempDirectory();
        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") });
        using var tree = new DartTree(runner, ("analysis_options.yaml", "analyzer: {enable-experiment: [macros]}\n"), ("packages/core/pubspec.yaml", "name: core\n"), ("packages/core/lib/core.dart", "int a = 1;\n"));
        tree.Resolved("packages/core", "core");

        var package = (await tree.PackagesAsync(runner)).Of("packages/core/lib/core.dart");

        Assert.Null(package.Lack);
        Assert.Equal([("packages/core/analysis_options.yaml", "macros")], package.Experiments.Select(each => (each.Key, string.Join(' ', each.Value))));
    }

    /// <summary>
    /// The experiments of the analyzer's configuration are what it turns on itself and by what it includes, a file beside it or a
    /// package's, each once; what else it says is not read.
    /// </summary>
    [Fact]
    public async Task TheExperimentsOfAConfiguration_AreItsOwnAndThoseItIncludes()
    {
        using var machine = new TempDirectory();
        using var tree = new DartTree(new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") }), ("analysis_options.yaml", """
            include: [more.yaml, package:rules/all.yaml]
            analyzer:
              plugins: [spy]
              enable-experiment: [macros]
            """), ("more.yaml", "include: analysis_options.yaml\nanalyzer: {enable-experiment: dot-shorthands}\n"), (Lib, "int a = 1;\n"));
        Directory.CreateDirectory(Path.Combine(tree.Beside, "rules", "lib"));
        File.WriteAllText(Path.Combine(tree.Beside, "rules", "lib", "all.yaml"), "analyzer: {enable-experiment: [macros, records]}\n");
        tree.Resolved(string.Empty, DartTree.Name, ("rules", Path.Combine(tree.Beside, "rules")));

        var package = (await tree.PackagesAsync(new DartMachine(new Dictionary<string, string> { ["dart"] = machine.Combine("sdk", "bin", "dart") }))).Of(Lib);

        Assert.Null(package.Lack);
        Assert.Equal(["dot-shorthands", "macros", "records"], Assert.Single(package.Experiments).Value);
    }

    /// <summary>A package one of whose files cannot be read is bound to nothing with what kept it, never said to have none, and another package of the tree is told as it is.</summary>
    [Fact]
    public async Task APackageThatCannotBeRead_IsSaidWithWhatKeptIt_NeverNotToBeThere()
    {
        using var machine = new TempDirectory();
        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") });
        using var tree = new DartTree(runner, (Lib, "int area() => 1;\n"), ("tool/pubspec.yaml", "name: tool\n"), ("tool/lib/a.dart", "int a = 1;\n"));
        tree.Resolved("tool", "tool");
        using var held = File.Open(Path.Combine(tree.Root, ".dart_tool", "package_config.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a read of a file another holds open.");

        var packages = await tree.PackagesAsync(runner);

        Assert.StartsWith($"its package in '{tree.Root}' could not be read: ", packages.Of(Lib).Lack!.Why, StringComparison.Ordinal);
        Assert.Null(packages.Of("tool/lib/a.dart").Lack);
    }

    /// <summary>An analyzer that ends as it is asked leaves each file of its packages bound to nothing with what it said, a lack asked again at the next sync, and never fails the sync.</summary>
    [Fact]
    public async Task AnAnalyzerThatEnds_LeavesItsPackagesUnboundWithWhatItSaid_AndIsAskedAgain()
    {
        using var machine = new TempDirectory();
        var sdk = machine.Combine("sdk");
        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(sdk, "3.9.0") }, answer: request => new ProcessResult(3, string.Empty, "no such snapshot", TimeSpan.Zero, false));
        using var tree = new DartTree(runner, (Lib, "int area() => 1;\n"));

        Assert.Equal([Lib], await tree.BindAsync());
        Assert.StartsWith($"the analyzer of the Dart 3.9.0 in '{sdk}' failed: ", tree[Lib].Lack!.Why, StringComparison.Ordinal);
        Assert.Equal("pubspec.yaml", tree[Lib].Lack!.Project);
        Assert.Equal(["--suppress-analytics", "language-server", "--protocol=analyzer", $"--cache={Path.Combine(tree.Beside, "place", "cache")}"], Assert.Single(runner.Started).Arguments);
        Assert.Equal("1", runner.Started[0].Environment["DART_SERVER_DISABLE_PUB_COMMAND"]);
        Assert.All(["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME", "DART_DATA_HOME"], name => Assert.Equal(Path.Combine(tree.Beside, "place", "home"), runner.Started[0].Environment[name]));

        Assert.Equal([Lib], await tree.BindAsync());
        Assert.Equal(2, runner.Started.Count);
    }

    /// <summary>
    /// An analyzer that breaks off once it answered the first files it is asked together costs each file of its packages, those answered too: what a generator wrote beside one, and what a class is built on,
    /// is in files not answered yet. The next bind asks them all, and the tree is as one bound well. Red where a file answered first is kept, with what the others would have told left out and never asked of again.
    /// </summary>
    [Fact]
    public async Task AnAnalyzerThatBreaksOff_CostsTheFilesItHadAnsweredToo_AndTheNextBindIsWhole()
    {
        (string Path, string Text)[] files =
        [
            ("lib/a.dart", "part 'a.g.dart';\nclass Model {}\nModel read() => _made();\n"),
            ("lib/b.dart", "import 'z.dart';\nabstract class Store { void save(); }\nclass Kept extends Base implements Store {}\n"),
            .. Enumerable.Range(0, DartAnalyzer.Together).Select(at => (string.Create(CultureInfo.InvariantCulture, $"lib/m{at:00}.dart"), "int m() => 1;\n")),
            ("lib/z.dart", "class Root { void save() {} }\nclass Base extends Root {}\n"),
        ];
        const string Generated = "part of 'a.dart';\nModel _made() => Model();\n";
        using var well = new DartTree(null, files);
        well.Ignored("lib/a.g.dart", Generated);
        await well.BindAsync();
        var breaking = new BreaksOff(new HarnessFactory().ProcessRunner);
        DartTree.Need(breaking);
        using var tree = new DartTree(breaking, files);
        tree.Ignored("lib/a.g.dart", Generated);
        breaking.At = 2;

        await tree.BindAsync();

        Assert.True(breaking.Broke);
        Assert.All(files, file => Assert.Contains("it takes nothing more: the pipe is closed", tree[file.Path].Lack?.Why, StringComparison.Ordinal));
        breaking.At = int.MaxValue;
        Assert.Equal(files.Select(file => file.Path), await tree.BindAsync());
        Assert.Contains(new ExtractEdge("generated:lib/a.g.dart:_made", "dart:lib/a.dart.Model", CodeEdgeKinds.Instantiates, 1), tree["lib/a.dart"].Edges!);
        Assert.All(files, file => Assert.Equal(Told(well[file.Path]), Told(tree[file.Path])));

        static string Told(FileExtract extract)
            => string.Join('\n', extract.References.Select(reference => $"{reference.From} {reference.Name}: {string.Join(' ', reference.Targets ?? [])}").Concat((extract.Edges ?? []).Select(edge => edge.ToString())).Concat(DartTree.Marks(extract)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What Dart was bound from that a disk takes no more of costs no file its binding: the older record goes, the sync says why, and the next binds all of it again, as a whole build. Red where the
    /// language is let go for it.
    /// </summary>
    [Fact]
    public async Task ARecordTheDiskDoesNotTake_IsTakenOut_AndSaid()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over([.. CodeGraphExtractors.OfThisBuild.All]).WithDart("shop");
        graph.Write("lib/a.dart", "int one() => 1;\nint two() => one();\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        var full = new FullDisk(graph.Harness.FileSystem, "files.json");
        graph.WithFiles(full);
        graph.Write("lib/a.dart", "int one() => 1;\nint two() => one();\nint three() => two();\n");
        full.IsFull = true;

        var synced = await graph.SyncAsync();

        Assert.True(full.Refused > 0);
        Assert.Contains($"what Dart was bound from could not be kept, so the next sync binds all of it again: {FullDisk.Why}", Assert.Single(synced.Notes), StringComparison.Ordinal);
        Assert.Contains(graph.Symbols().Edges, edge => edge.From.EndsWith(".three", StringComparison.Ordinal) && edge.To.EndsWith(".two", StringComparison.Ordinal));
        Assert.Empty(full.Standing(graph.Run.GraphDirectory));

        full.IsFull = false;
        Assert.Empty((await graph.SyncAsync()).Notes);
        await TypeScriptEndsTests.AsAWholeBuildAsync(graph);
    }

    /// <summary>A machine whose analyzer takes nothing more as it is asked of files together for the <see cref="At"/>th time.</summary>
    private sealed class BreaksOff(IProcessRunner machine) : IProcessRunner
    {
        public int At { get; set; } = int.MaxValue;

        public bool Broke { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => machine.RunAsync(request.StandardInput is { } input ? request with { StandardInput = ChildInput.WrittenBy((stream, exited) => input.WriteTo(new Until(stream, this), exited)) } : request, cancellationToken);

        public ProgramLocation Locate(string command) => machine.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => machine.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => machine.Sees(environment);

        private sealed class Until(Stream to, BreaksOff breaks) : MemoryStream
        {
            private int _asked;

            public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                if (System.Text.Encoding.UTF8.GetString(buffer).Contains("\"analysis.setPriorityFiles\"", StringComparison.Ordinal) && ++_asked == breaks.At)
                {
                    breaks.Broke = true;
                    throw new IOException("the pipe is closed");
                }

                to.Write(buffer);
            }

            public override void Flush() => to.Flush();
        }
    }

    /// <summary>
    /// The keys of a tree's files are told in work linear in its files and imports: of a chain, each importing the next, and of a ring,
    /// twice the files is about twice the work, and a change of the last is a change of each one's.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheKeysOfATreesFiles_AreToldInLinearWork_AndMoveWithWhatTheySee(bool ring)
    {
        var (few, many) = (Told(200, "a").Steps, Told(400, "a").Steps);

        Assert.True(many <= (2 * few) + 20, string.Create(CultureInfo.InvariantCulture, $"{few} steps for 200 files, {many} for 400"));
        Assert.Empty(Told(50, "a").Keys.Intersect(Told(50, "b").Keys));

        (long Steps, IReadOnlyList<string> Keys) Told(int count, string last)
        {
            IReadOnlyList<string> keys = [];
            var walk = new DartKeys(path => int.Parse(path, CultureInfo.InvariantCulture) is var at && at < count - 1 ? ("shown", [Name(at + 1)]) : ("shown " + last, ring ? [Name(0)] : []));
            var steps = Work.Counted(() => keys = [.. Enumerable.Range(0, count).Select(at => walk.Of(Name(at), "blob"))]);
            return (steps, keys);
        }

        static string Name(int at) => at.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>What a class answers by members it takes is told in work linear in the members of the types it is built on.</summary>
    [Fact]
    public void WhatAClassAnswers_IsToldInLinearWork()
    {
        var (few, many) = (Steps(200), Steps(400));

        Assert.True(many <= (2 * few) + 20, string.Create(CultureInfo.InvariantCulture, $"{few} steps for 200 members, {many} for 400"));

        static long Steps(int count)
        {
            var types = new[] { Type("I", []), Type("B", []), new DartTypeFacts("C", "class", 1, [new(CodeEdgeKinds.Inherits, "B"), new(CodeEdgeKinds.Implements, "I")], []) }.ToDictionary(type => type.Id);
            var found = new List<(string, string)>();
            var steps = Work.Counted(() => found.AddRange(new DartAnswers(id => types.GetValueOrDefault(id)).Of(types["C"])));
            Assert.Equal(count, found.Count);
            return steps;

            DartTypeFacts Type(string id, IReadOnlyList<DartSuper> supers) => new(id, "class", 1, supers, [.. Enumerable.Range(0, count).Select(at => new DartMemberFacts($"m{at}", $"{id}.m{at}", id == "B", null))]);
        }
    }
}
