using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.ToolServers;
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
        Assert.Equal(["references outside:dart:core:double", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.area"], DartTree.Links(use, "dart:lib/use.dart.made"));
        Assert.Equal(
            ["references dart:lib/shapes.dart.Circle", "references dart:lib/shapes.dart.Circle", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Circle.operator+", "instantiates dart:lib/shapes.dart.Circle"],
            DartTree.Links(use, "dart:lib/use.dart.sum"));
        Assert.Equal(
            ["references dart:lib/shapes.dart.Circle", "uses dart:lib/shapes.dart.Circle.made", "calls outside:dart:core:num.operator+", "references dart:lib/shapes.dart.Circle", "instantiates dart:lib/shapes.dart.Circle", "calls dart:lib/shapes.dart.Doubled.twice"],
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
        Assert.Equal(["references dart:lib/src/b.dart.Box", "instantiates dart:lib/src/b.dart.Box", "references dart:lib/src/b.dart.Tint"], Of(forms, "dart:lib/forms.dart.constructs"));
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

        Assert.Equal([("main", true), ("'none'", false)], tree["test/own_test.dart"].Nodes.Select(node => (node.Name, node.Test)));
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
    /// A file a generator writes and git ignores is read by the analyzer and linked by no graph: a name it declares is said, not
    /// linked and not called outside the repository, and one written again names its package as moved.
    /// </summary>
    [Fact]
    public async Task AnIgnoredGeneratedFile_IsSaidWhereItIsNamed_AndSeenWhereItMoves()
    {
        using var tree = new DartTree(null, ("lib/model.dart", "part 'model.g.dart';\nclass Model {}\nModel read() => _made();\n"));
        tree.Ignored("lib/model.g.dart", "part of 'model.dart';\nModel _made() => Model();\n");

        await tree.BindAsync();

        Assert.Equal(["references dart:lib/model.dart.Model"], DartTree.Links(tree["lib/model.dart"], "dart:lib/model.dart.read"));
        Assert.Equal(
            ["3 unplaced: _made names what 'lib/model.g.dart' declares, which the graph does not link: a file a generator writes and git ignores, or one kept out"],
            DartTree.Marks(tree["lib/model.dart"]));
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
    /// What a package's <c>analysis_options.yaml</c> says is never handed to the analyzer but the experiments it turns on: a plugin it
    /// names, which would be code of the project's choosing run beside it, is not started, and nothing is written in the project.
    /// </summary>
    [Fact]
    public async Task AnAnalyzersPlugin_IsNeverRun_AndNothingIsWrittenInTheProject()
    {
        using var tree = new DartTree(null, (Lib, "int area() => 1;\n"), ("analysis_options.yaml", "analyzer:\n  plugins: [spy]\n  exclude: [lib/**]\n"));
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

        DartPackageConfig Resolved(string flutter) => new("config", "digest", new Dictionary<string, DartListedPackage>(), machine.Combine(flutter), null);
    }

    /// <summary>
    /// The experiments of the analyzer's configuration are what it turns on itself and by what it includes, a file beside it or a
    /// package's, each once; what else it says is not read.
    /// </summary>
    [Fact]
    public void TheExperimentsOfAConfiguration_AreItsOwnAndThoseItIncludes()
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

        var package = new DartPackages(tree.Tree(), new DartMachine(new Dictionary<string, string> { ["dart"] = machine.Combine("sdk", "bin", "dart") }), DartTree.Files, TestHost.System).Of(Lib);

        Assert.Null(package.Lack);
        Assert.Equal(["dot-shorthands", "macros", "records"], Assert.Single(package.Experiments).Value);
    }

    /// <summary>A package one of whose files cannot be read is bound to nothing with what kept it, never said to have none, and another package of the tree is told as it is.</summary>
    [Fact]
    public void APackageThatCannotBeRead_IsSaidWithWhatKeptIt_NeverNotToBeThere()
    {
        using var machine = new TempDirectory();
        var runner = new DartMachine(new Dictionary<string, string> { ["dart"] = DartMachine.Sdk(machine.Combine("sdk"), "3.9.0") });
        using var tree = new DartTree(runner, (Lib, "int area() => 1;\n"), ("tool/pubspec.yaml", "name: tool\n"), ("tool/lib/a.dart", "int a = 1;\n"));
        tree.Resolved("tool", "tool");
        using var held = File.Open(Path.Combine(tree.Root, ".dart_tool", "package_config.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a read of a file another holds open.");

        var packages = new DartPackages(tree.Tree(), runner, DartTree.Files, TestHost.System);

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
        Assert.All(["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA"], name => Assert.Equal(Path.Combine(tree.Beside, "place", "home"), runner.Started[0].Environment[name]));

        Assert.Equal([Lib], await tree.BindAsync());
        Assert.Equal(2, runner.Started.Count);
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
