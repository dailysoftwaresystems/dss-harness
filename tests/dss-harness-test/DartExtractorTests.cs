using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Dart's implementation over the structural scanner, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class DartExtractorTests : CodeGraphExtractorContractTests<DartExtractor>
{
    internal const string Shapes = """
        /// Geometry of shapes.
        library shapes;

        import 'dart:math' as math;
        import 'src/base.dart';
        export 'src/circle.dart' show Circle;

        part 'src/shapes_part.dart';

        /// A shape with an area.
        abstract class Shape extends Base with Describe implements Comparable<Shape> {
          const Shape(this.name);

          final String name;

          /// The area.
          double get area;

          @override
          int compareTo(Shape other) => area.compareTo(other.area);

          void describe() {
            final printer = Printer();
            printer.write('$name: ${_format(area)}');
            _log(name);
          }
        }

        class Square extends Shape {
          Square(this.side) : super('square');

          Square.unit() : this(1);

          factory Square.fromJson(Map<String, dynamic> json) => Square(json['side'] as double);

          final double side;

          @override
          double get area => side * side;

          Square operator +(Square other) => Square(side + other.side);

          set width(double value) {}
        }

        mixin Describe {
          String label() => 'shape';
        }

        enum Kind implements Comparable<Kind> {
          round('r'),
          angular.named();

          const Kind(this.code);

          const Kind.named() : code = 'a';

          final String code;

          @override
          int compareTo(Kind other) => code.compareTo(other.code);
        }

        extension ShapeArea on Shape {
          bool get isLarge => area > 10;

          double doubled() => area * 2;
        }

        extension type const Meters(double value) implements double {
          Meters plus(Meters other) => Meters(value + other.value);
        }

        typedef ShapeVisitor = void Function(Shape shape);

        double totalArea(List<Shape> shapes, {required ShapeVisitor visit, int limit = 3}) {
          var sum = 0.0;
          for (final shape in shapes) {
            visit(shape);
            sum += shape.area;
            shape.describe();
          }
          return math.max(sum, 0) + shapes.first.doubled();
        }
        """;

    internal const string Base = """
        /// What every shape is built on.
        class Base {
          void hello() {}
        }

        class Printer {
          void write(String text) {
            print(text);
          }
        }
        """;

    internal const string ShapesPart = """
        part of '../shapes.dart';

        void _log(String text) {
          Printer().write(text);
        }

        String _format(double value) => value.toStringAsFixed(2);
        """;

    internal const string Circle = """
        import 'base.dart';

        class Circle extends Base {
          Circle(this.radius);

          final double radius;

          double get area => 3.14 * radius * radius;
        }
        """;

    internal const string Model = """
        import 'package:json_annotation/json_annotation.dart';

        part 'model.g.dart';

        @JsonSerializable()
        class Model {
          Model(this.id);

          factory Model.fromJson(Map<String, dynamic> json) => _$ModelFromJson(json);

          final String id;
        }
        """;

    internal const string ModelGenerated = """
        // GENERATED CODE - DO NOT MODIFY BY HAND

        part of 'model.dart';

        Model _$ModelFromJson(Map<String, dynamic> json) => Model(json['id'] as String);
        """;

    internal const string ShapesTest = """
        import 'package:test/test.dart';
        import '../lib/shapes.dart';

        void main() {
          group('Square', () {
            test('has an area', () {
              final square = Square(2);
              expect(square.area, 4);
              square.describe();
            });
          });

          test('circles are exported', () {
            final circle = Circle(1);
            expect(circle.area, greaterThan(3));
          });
        }
        """;

    internal const string Configuration = """
        Future<void> testExecutable(Future<void> Function() testMain) async {
          await testMain();
        }
        """;

    internal const string Store = """
        import 'dart:io';
        import 'package:path/path.dart' as p;

        String load() {
          for (final part in Directory('lib/src').listSync()) {}
          return File(p.join('lib', 'model.dart')).readAsStringSync();
        }
        """;

    private const string Reads = """
        const String greeting = 'hello world';

        enum Kind { one, two }

        class Reader {
            int own = 0;

            int take() {
                const local = 4;
                own += local;
                final Kind which = Kind.one;
                return '$greeting padding ${which.name} part'.length + switch (which) { Kind.two => 2, _ => 0 };
            }
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("src/reads.dart", Reads)
        {
            Nodes =
            [
                new("dart:src/reads.dart.greeting", CodeNodeKinds.Member, (1, 1)),
                new("dart:src/reads.dart.Kind", CodeNodeKinds.Type, (3, 3)),
                new("dart:src/reads.dart.Kind.one", CodeNodeKinds.Member, (3, 3)),
                new("dart:src/reads.dart.Kind.two", CodeNodeKinds.Member, (3, 3)),
                new("dart:src/reads.dart.Reader", CodeNodeKinds.Type, (5, 14)),
                new("dart:src/reads.dart.Reader.own", CodeNodeKinds.Member, (6, 6)),
                new("dart:src/reads.dart.Reader.take", CodeNodeKinds.Member, (8, 13)),
            ],
        },
        new("lib/shapes.dart", Shapes)
        {
            Nodes =
            [
                new("dart:lib/shapes.dart.Shape", CodeNodeKinds.Type, (11, 27)),
                new("dart:lib/shapes.dart.Shape.new", CodeNodeKinds.Member, (12, 12)),
                new("dart:lib/shapes.dart.Shape.area", CodeNodeKinds.Member, (17, 17)),
                new("dart:lib/shapes.dart.Shape.compareTo", CodeNodeKinds.Member, (19, 20)),
                new("dart:lib/shapes.dart.Square.unit", CodeNodeKinds.Member, (32, 32)),
                new("dart:lib/shapes.dart.Square.operator+", CodeNodeKinds.Member, (41, 41)),
                new("dart:lib/shapes.dart.Square.width=", CodeNodeKinds.Member, (43, 43)),
                new("dart:lib/shapes.dart.Describe", CodeNodeKinds.Type, (46, 48)),
                new("dart:lib/shapes.dart.Kind.angular", CodeNodeKinds.Member, (52, 52)),
                new("dart:lib/shapes.dart.ShapeArea.doubled", CodeNodeKinds.Member, (67, 67)),
                new("dart:lib/shapes.dart.Meters.value", CodeNodeKinds.Member, (70, 70)),
                new("dart:lib/shapes.dart.ShapeVisitor", CodeNodeKinds.Type, (74, 74)),
                new("dart:lib/shapes.dart.totalArea", CodeNodeKinds.Member, (76, 84)),
            ],
            Edges =
            [
                new("file:lib/shapes.dart", "file:lib/src/base.dart", CodeEdgeKinds.Imports, 5, CodeConfidences.Exact),
                new("file:lib/shapes.dart", "file:lib/src/circle.dart", CodeEdgeKinds.Imports, 6, CodeConfidences.Exact),
                new("file:lib/shapes.dart", "file:lib/src/shapes_part.dart", CodeEdgeKinds.Imports, 8, CodeConfidences.Exact),
            ],
        },
        new("lib/src/base.dart", Base)
        {
            Nodes = [new("dart:lib/src/base.dart.Base", CodeNodeKinds.Type, (2, 4)), new("dart:lib/src/base.dart.Printer.write", CodeNodeKinds.Member, (7, 9))],
        },
        new("lib/src/shapes_part.dart", ShapesPart)
        {
            Nodes = [new("dart:lib/shapes.dart._log", CodeNodeKinds.Member, (3, 5)), new("dart:lib/shapes.dart._format", CodeNodeKinds.Member, (7, 7))],
            Edges =
            [
                new("file:lib/src/shapes_part.dart", "file:lib/shapes.dart", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
            ],
        },
        new("lib/src/circle.dart", Circle)
        {
            Nodes = [new("dart:lib/src/circle.dart.Circle", CodeNodeKinds.Type, (3, 9))],
        },
        new("lib/model.dart", Model)
        {
            Nodes = [new("dart:lib/model.dart.Model", CodeNodeKinds.Type, (5, 12)), new("dart:lib/model.dart.Model.fromJson", CodeNodeKinds.Member, (9, 9))],
        },
        new("lib/model.g.dart", ModelGenerated)
        {
            Nodes = [new("dart:lib/model.dart._$ModelFromJson", CodeNodeKinds.Member, (5, 5))],
        },
        new("test/shapes_test.dart", ShapesTest)
        {
            Nodes =
            [
                new("dart:test/shapes_test.dart.main.'Square'", CodeNodeKinds.Member, (5, 11)),
                new("dart:test/shapes_test.dart.main.'Square'.'has an area'", CodeNodeKinds.Member, (6, 10)),
                new("dart:test/shapes_test.dart.main.'circles are exported'", CodeNodeKinds.Member, (13, 16)),
            ],
            Edges =
            [

                // What Flutter runs around each test file below its folder.
                new("dart:test/shapes_test.dart.main", "dart:test/flutter_test_config.dart.testExecutable", CodeEdgeKinds.References, 4, CodeConfidences.Exact),
            ],
        },
        new("test/flutter_test_config.dart", Configuration)
        {
            Nodes = [new("dart:test/flutter_test_config.dart.testExecutable", CodeNodeKinds.Member, (1, 3))],
        },
        new("lib/src/store.dart", Store)
        {
            Nodes = [new("dart:lib/src/store.dart.load", CodeNodeKinds.Member, (4, 7))],
            Edges =
            [
                // A folder the code lists, and a file whose path it joins.
                new("dart:lib/src/store.dart.load", "files:lib/src/**", CodeEdgeKinds.Reads, 5, CodeConfidences.Unique),
                new("dart:lib/src/store.dart.load", "file:lib/model.dart", CodeEdgeKinds.Reads, 6, CodeConfidences.Unique),
            ],
        },
    ];

    /// <summary>
    /// Comments - nested block ones among them - and strings - raw, triple-quoted over lines, holding what reads as code or
    /// a comment - are never read as code; an interpolation's code is, its own strings and braces with it, and a name may
    /// hold a dollar.
    /// </summary>
    [Fact]
    public void CommentsAndStrings_AreNeverReadAsCode_ButAnInterpolationsCodeIs()
    {
        var extract = Read("lib/a.dart", """
            void go() {
              /* first(1); /* nested(2); */ still(3); */
              // fourth(4);
              final raw = r'${fifth(5)}';
              final long = '''
                sixth(6) // not a comment
              ''';
              final it = "it's ${seventh(eighth('${ninth({1: 2})}'))} done";
              _$tenth(10);
            }
            """);

        Assert.Equal(["seventh", "eighth", "ninth", "_$tenth"], Calls(extract, "dart:lib/a.dart.go"));
        Assert.Equal((1, 10), Lines(extract, "dart:lib/a.dart.go"));
    }

    /// <summary>
    /// Every kind of declaration is a node of its sub-kind and name: classes with their modifiers, mixins, enums and their
    /// values, extensions - one with no name named extension - extension types, typedefs of both forms, functions, getters,
    /// setters by their name and =, operators by operator and their symbol, fields and variables each, constants, and
    /// constructors - new, named, factory, const, external, redirecting.
    /// </summary>
    [Fact]
    public void EveryKindOfDeclaration_IsANodeOfItsSubKind_NamedAsDartCallsIt()
    {
        var extract = Read("lib/k.dart", """
            sealed class A {}
            abstract base class B {}
            interface class C {}
            final class D {}
            mixin class E {}
            base mixin M on A {}
            enum Color { red, green }
            extension on String { int get twice => length * 2; }
            extension type Id._(int value) {}
            typedef Pair = (int, int);
            typedef int Compare(int a, int b);
            const limit = 3;
            var count = 0, total = 1;

            class Box<T> {
              Box(this.value);
              Box.empty() : this(null);
              factory Box.of(T value) = Box<T>;
              external Box.native();
              static const zero = 0;
              late final T value;
              T get current => value;
              set current(T next) => value = next;
              bool operator ==(Object other) => false;
              void operator []=(int at, T to) {}
              Box<T> operator -() => this;
            }
            """);

        Assert.Equal(
            [
                ("A", "class", "sealed"), ("B", "class", "abstract base"), ("C", "class", "interface"), ("D", "class", "final"), ("E", "class", "mixin"),
                ("M", "mixin", "base"), ("Color", "enum", ""), ("values", "constant", "static"), ("red", "constant", ""), ("green", "constant", ""), ("extension", "extension", ""),
                ("twice", "getter", ""), ("Id", "extensionType", ""), ("value", "field", "final"), ("_", "constructor", ""), ("Pair", "typedef", ""),
                ("Compare", "typedef", ""), ("limit", "constant", "const"), ("count", "variable", ""), ("total", "variable", ""), ("Box", "class", ""),
                ("new", "constructor", ""), ("empty", "constructor", "redirecting"), ("of", "constructor", "factory redirecting"),
                ("native", "constructor", "external"), ("zero", "constant", "static const"), ("value", "field", "late final"), ("current", "getter", ""),
                ("current=", "setter", ""), ("operator==", "operator", ""), ("operator[]=", "operator", ""), ("operator-", "operator", ""),
            ],
            extract.Nodes.Select(node => (node.Name, node.SubKind!, string.Join(' ', node.Modifiers))));
        Assert.Equal("dart:lib/k.dart.Box.operator[]=", Assert.Single(extract.Nodes, node => node.Name == "operator[]=").Id);
        Assert.Equal("lib/k.dart", Assert.Single(extract.Nodes, node => node.Name == "extension").SeenIn?.Whole());
        Assert.Equal("String", Assert.Single(extract.Nodes, node => node.Name == "twice").Extends);
        Assert.Equal("lib/k.dart", Assert.Single(extract.Nodes, node => node.Name == "twice").SeenIn?.Whole());
        Assert.Equal(["A"], extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Inherits).Select(reference => reference.Name));
        Assert.True(Assert.Single(extract.Nodes, node => node.Name == "native").Prototype);
    }

    /// <summary>
    /// An extension on its own type parameter extends every type that parameter may be: the type its bound names, or the
    /// language's root type where it has none - so its members are reached from a value of any type - never the parameter's
    /// name, which no type is.
    /// </summary>
    [Fact]
    public void AnExtensionOnItsOwnTypeParameter_ExtendsItsBound_ElseTheRootType()
    {
        var extract = Read("lib/e.dart", """
            extension Any<T> on T {
              T also() => this;
            }

            extension Numbers<T extends num> on T? {
              T twice() => this! * 2 as T;
            }

            extension Lists<T> on List<T> {
              T first2() => this[0];
            }
            """);

        Assert.Equal(
            [("also", "Object"), ("twice", "num"), ("first2", "List")],
            extract.Nodes.Where(node => node.Extends is not null).Select(node => (node.Name, node.Extends!)));
    }

    /// <summary>
    /// A callable takes from its required positional and required named parameters to all of them, an initializing one
    /// among them; a getter takes none at all, and is a value of the type it answers.
    /// </summary>
    [Fact]
    public void ACallablesArity_IsItsRequiredParametersToAllOfThem_AndAGetterIsAValue()
    {
        var extract = Read("lib/p.dart", """
            class P {
              P(this.a, [int b = 1, int? c]);
              P.named({required int a, String? b, int c = 2});
              int a = 0;
              void f(int x, {required int y, int z = 0}) {}
              void g([int? x]) {}
              List<int> get all => [];
            }
            """);

        Assert.Equal((1, 3), Arity(extract, "dart:lib/p.dart.P.new"));
        Assert.Equal((1, 3), Arity(extract, "dart:lib/p.dart.P.named"));
        Assert.Equal((2, 3), Arity(extract, "dart:lib/p.dart.P.f"));
        Assert.Equal((0, 1), Arity(extract, "dart:lib/p.dart.P.g"));
        Assert.Equal(((int?)null, (int?)null, "List"), (Node(extract, "dart:lib/p.dart.P.all").MinArity, Node(extract, "dart:lib/p.dart.P.all").MaxArity, Node(extract, "dart:lib/p.dart.P.all").ValueType));
    }

    /// <summary>
    /// A library's file and its parts are one open scope: a part named by a URI beside it, or under the lib/ directory its
    /// path is under for a package: one, puts its declarations in the library's; one named by the library's name in that
    /// name, which the library declares beside its own; a private name is kept to the library.
    /// </summary>
    [Fact]
    public void ALibrarysParts_PutTheirDeclarationsInItsScope_HoweverTheyNameIt()
    {
        var byUri = Read("lib/src/a_part.dart", "part of '../a.dart';\nvoid _hidden() {}\nvoid shown() {}\n");
        var byPackage = Read("packages/shapes/lib/src/b.g.dart", "part of 'package:shapes/src/b.dart';\nvoid shown() {}\n");
        var byName = Read("lib/c_part.dart", "part of shapes.c;\nvoid shown() {}\n");
        var library = Read("lib/c.dart", "library shapes.c;\npart 'c_part.dart';\nvoid go() {}\n");

        Assert.Equal(["dart:lib/a.dart._hidden", "dart:lib/a.dart.shown"], byUri.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal(["lib/a.dart", null], byUri.Nodes.Select(node => node.SeenIn?.Whole()));
        Assert.Equal(new ExtractImport(CodeImportForms.Relative, "../a.dart", 1) { Shares = true }, Assert.Single(byUri.Imports));
        Assert.Equal("dart:packages/shapes/lib/src/b.dart.shown", Assert.Single(byPackage.Nodes).Id);
        Assert.Equal(CodeImportForms.Address, Assert.Single(byPackage.Imports).Form);
        Assert.Equal("dart:shapes.c.shown", Assert.Single(byName.Nodes).Id);
        Assert.Empty(byName.Imports);
        Assert.Equal(
            [new ExtractScope("lib/c.dart", Open: true) { Parent = "shapes.c" }, new ExtractScope("shapes.c", Open: true) { Parent = "lib/c.dart" }],
            library.Scopes);
        Assert.Empty(byUri.Scopes);
    }

    /// <summary>
    /// An import or an export carries its prefix, its combinators and whether it is deferred as Dart writes them; each of
    /// its configurations' URIs is an import of its own, with them; a dart: library and a package are imports by an address.
    /// </summary>
    [Fact]
    public void AnImport_CarriesItsPrefix_ItsCombinators_AndItsConfigurations()
    {
        var extract = Read("lib/i.dart", """
            import 'dart:async';
            import 'package:http/http.dart' deferred as http show get, post hide put;
            import 'stub.dart' if (dart.library.io) 'io.dart' if (dart.library.js_interop) 'web.dart' as platform;
            export 'src/api.dart' hide Internal;
            """);

        Assert.Equal(
            [
                new ExtractImport(CodeImportForms.Address, "dart:async", 1),
                new ExtractImport(CodeImportForms.Address, "package:http/http.dart", 2) { Prefix = "http" },
                new ExtractImport(CodeImportForms.Relative, "stub.dart", 3) { Prefix = "platform" },
                new ExtractImport(CodeImportForms.Relative, "io.dart", 3) { Prefix = "platform" },
                new ExtractImport(CodeImportForms.Relative, "web.dart", 3) { Prefix = "platform" },
                new ExtractImport(CodeImportForms.Relative, "src/api.dart", 4) { Export = true },
            ],
            extract.Imports.Select(import => import with { Show = null, Hide = null }));
        Assert.Equal(["get", "post"], extract.Imports[1].Show!);
        Assert.Equal(["put"], extract.Imports[1].Hide!);
        Assert.Equal(["Internal"], extract.Imports[5].Hide!);
    }

    /// <summary>
    /// In a test file - under test/, or ending _test.dart - each test, testWidgets and group call is a test node named by
    /// its description, held by what it is written in, what it calls its own, and main a test itself; elsewhere such a
    /// call is a call.
    /// </summary>
    [Fact]
    public void ATestFilesTestCalls_AreTestNodes_AndElsewhereCalls()
    {
        const string Text = """
            void main() {
              group('a $name', () {
                testWidgets('renders', (tester) async {
                  render();
                });
              });
              test("counts", () => count());
            }
            """;

        var tests = Read("app/widget_test.dart", Text);
        var plain = Read("lib/main.dart", Text);

        Assert.Equal(
            [("main", null, true), ("'a $name'", "testGroup", true), ("'renders'", "test", true), ("\"counts\"", "test", true)],
            tests.Nodes.Select(node => (node.Name, node.SubKind == "function" ? null : node.SubKind, node.Test)));
        Assert.Equal(["testWidgets", "render"], Calls(tests, "dart:app/widget_test.dart.main.'a $name'.'renders'"));
        Assert.Equal(["test", "count"], Calls(tests, "dart:app/widget_test.dart.main.\"counts\""));
        Assert.Equal(["main", "'a $name'", "'renders'", "\"counts\""], Read("test/helpers.dart", Text).Nodes.Where(node => node.Test).Select(node => node.Name));
        Assert.Equal(["group", "testWidgets", "render", "test", "count"], Calls(plain, "dart:lib/main.dart.main"));
    }

    /// <summary>A file a generator writes is answered generated: by the ending its generator names it with, or by what its first lines say.</summary>
    [Fact]
    public void GeneratedDart_IsAnsweredGenerated_ByItsNameOrItsFirstLines()
    {
        Assert.Equal("its name ends .freezed.dart, as a generator names what it writes", Read("lib/a.freezed.dart", "void x() {}").Generated);
        Assert.Equal("its name ends .pb.dart, as a generator names what it writes", Read("lib/a.pb.dart", "void x() {}").Generated);
        Assert.Equal("its first lines say DO NOT MODIFY BY HAND, as a generator writes", Read("lib/a.dart", "// GENERATED CODE - DO NOT MODIFY BY HAND\nvoid x() {}").Generated);
        Assert.Null(Read("lib/a.dart", "void x() {}").Generated);
    }

    /// <summary>
    /// A package's import by its address is found through the root its pubspec declares - its lib/ - from a file of
    /// another package, as the pubspec's dependency names the package.
    /// </summary>
    [Fact]
    public void APackagesImport_IsFoundThroughTheRootItsPubspecDeclares()
    {
        var linked = Link(
            ("packages/shapes/pubspec.yaml", "name: shapes\n"),
            ("packages/shapes/lib/shapes.dart", "export 'src/square.dart';\n"),
            ("packages/shapes/lib/src/square.dart", "class Square {}\n"),
            ("app/pubspec.yaml", "name: app\ndependencies:\n  shapes:\n    path: ../packages/shapes\n"),
            ("app/lib/main.dart", "import 'package:shapes/shapes.dart';\nvoid main() { Square(); }\n"));

        EdgeAssert.Held(new CodeEdge("file:app/lib/main.dart", "file:packages/shapes/lib/shapes.dart", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact), linked);
        EdgeAssert.Held(new CodeEdge("pubspec:app/pubspec.yaml", "pubspec:packages/shapes/pubspec.yaml", CodeEdgeKinds.ProjectReference, 3, CodeConfidences.Unique), linked);
    }

    /// <summary>
    /// Types nested five thousand deep are read whole - each a node, the innermost's method's body read, the function after
    /// them read, nothing marked - in a child given a small stack: a reading of a type's members that recursed a frame a type
    /// would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ABlockFiveThousandDeep_IsReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "5000 work 0 True", ""), await ChildRun.MethodAsync(typeof(DartExtractorTests), nameof(TypesFiveThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="ABlockFiveThousandDeep_IsReadWhole"/>: how many types it reads, what the innermost's method
    /// calls, how many places it marks dynamic, and whether it reads the function after them.
    /// </summary>
    internal static string TypesFiveThousandDeep() => SmallStack.Run(() =>
    {
        var extract = Read("lib/b.dart", string.Concat(Enumerable.Repeat("class A { ", Deep)) + "void go() { work(); } " + new string('}', Deep) + "\nvoid after() {}\n");
        var go = Assert.Single(extract.Nodes, node => node.Name == "go").Id;

        return string.Create(CultureInfo.InvariantCulture, $"{extract.Nodes.Count(node => node.Name == "A")} {string.Join(',', Calls(extract, go.Whole()))} {extract.Dynamic.Count} {extract.Nodes.Any(node => node.Id == "dart:lib/b.dart.after")}");
    });

    /// <summary>
    /// Interpolations nested five thousand deep - each a call whose argument is a string of the next - are read whole, each
    /// a run of code read in its turn, nothing marked, in a child given a small stack: a reading that recursed a frame an
    /// interpolation would overflow it.
    /// </summary>
    [Fact]
    public async Task AnInterpolationFiveThousandDeep_IsReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "5001 print 5000 0", ""), await ChildRun.MethodAsync(typeof(DartExtractorTests), nameof(InterpolationsFiveThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="AnInterpolationFiveThousandDeep_IsReadWhole"/>: how many calls the function makes, its first,
    /// how many of them are of f, and how many places it marks dynamic.
    /// </summary>
    internal static string InterpolationsFiveThousandDeep() => SmallStack.Run(() =>
    {
        var extract = Read("lib/a.dart", "void go() { print(" + string.Concat(Enumerable.Repeat("'${f(", Deep)) + string.Concat(Enumerable.Repeat(")}'", Deep)) + "); }");
        var calls = Calls(extract, "dart:lib/a.dart.go").ToList();

        return string.Create(CultureInfo.InvariantCulture, $"{calls.Count} {calls[0]} {calls.Count(call => call == "f")} {extract.Dynamic.Count}");
    });

    /// <summary>
    /// Test groups nested five thousand deep are read whole - each a node held by the one it is in, the innermost test's
    /// calls its own, nothing marked - in a child given a small stack: a reading that recursed a frame a group would
    /// overflow it.
    /// </summary>
    [Fact]
    public async Task ATestGroupFiveThousandDeep_IsReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "5000 True test,work 0", ""), await ChildRun.MethodAsync(typeof(DartExtractorTests), nameof(TestGroupsFiveThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>
    /// The child of <see cref="ATestGroupFiveThousandDeep_IsReadWhole"/>: how many groups it reads, whether each but the
    /// first is held by the group before it, what the innermost test calls, and how many places it marks dynamic.
    /// </summary>
    internal static string TestGroupsFiveThousandDeep() => SmallStack.Run(() =>
    {
        var extract = Read("test/a_test.dart", "void main() { " + string.Concat(Enumerable.Repeat("group('g', () { ", Deep)) + "test('t', () { work(); });" + string.Concat(Enumerable.Repeat("}); ", Deep)) + "}");
        var groups = extract.Nodes.Where(node => node.SubKind == "testGroup").ToList();
        var test = Assert.Single(extract.Nodes, node => node.SubKind == "test");
        var held = groups.Skip(1).Select((group, at) => group.Parent == groups[at].Id).All(holds => holds) && test.Parent == groups[^1].Id;

        return string.Create(CultureInfo.InvariantCulture, $"{groups.Count} {held} {string.Join(',', Calls(extract, test.Id.Whole()))} {extract.Dynamic.Count}");
    });

    /// <summary>
    /// Any name but a reserved word's names a function, a method or a local - of, show, get, on among them - and a
    /// member's call is a call whatever its name spells after its receiver's dot: when, new; an augmentation is passed
    /// over, its body with it.
    /// </summary>
    [Fact]
    public void AnyNameButAReservedWord_NamesAMember_AndAMembersCallIsACall()
    {
        var extract = Read("lib/t.dart", """
            class Theme2 {
              static Theme2 of(BuildContext context) => lookup(context);
              void show() { render(); }
              int get(int i) => i;
              void on(String event) {}
              void go(AsyncValue<int> value) {
                final show = Theme2();
                show.on('x');
                value.when(data: (d) => d, error: (e, s) => 0);
                Theme2.new();
              }
            }

            augment class Theme2 {
              void added() { hidden(); }
            }

            augment void topLevel() { hidden(); }
            """);

        Assert.Equal(["of", "show", "get", "on", "go"], extract.Nodes.Where(node => node.Kind == CodeNodeKinds.Member).Select(node => node.Name));
        Assert.Single(extract.Nodes, node => node.Name == "Theme2");
        Assert.Equal(["lookup"], Calls(extract, "dart:lib/t.dart.Theme2.of"));
        Assert.Equal(["render"], Calls(extract, "dart:lib/t.dart.Theme2.show"));
        Assert.Equal(["Theme2", "on", "when", "new"], Calls(extract, "dart:lib/t.dart.Theme2.go"));
        Assert.DoesNotContain(extract.References, reference => reference.Name == "hidden");
    }

    /// <summary>
    /// A call's arity counts no comma that ends its arguments, nor the commas of a type's arguments - after as or is, or
    /// a literal's - and an expression's comparisons are no type's arguments.
    /// </summary>
    [Fact]
    public void ACallsArity_CountsNoCommaThatEndsIt_NorATypesArguments()
    {
        var text = """
            int add(int a, int b) => a + b;
            class Address { Address.fromJson(Map<String, dynamic> json); }
            enum Size { small(1, 2,), large(3, 4); const Size(this.w, this.h); final int w; final int h; }
            void main() {
              add(
                1,
                2,
              );
              Address.fromJson(json['a'] as Map<String, dynamic>);
              add(<String, int>{'a': 1}.length, x is Map<String, int> ? 1 : 0);
              add(a < b, c > d);
              add(const <String, int>{}, 1);
              add(x << 1, y >> 1);
              add(<int>[1, 2].first, 1);
              add(!<String, int>{}.isEmpty ? 1 : 0, a! < b);
            }
            """;
        var extract = Read("lib/a.dart", text);

        Assert.Equal(
            [("add", 2), ("fromJson", 1), ("add", 2), ("add", 2), ("add", 2), ("add", 2), ("add", 2), ("add", 2)],
            extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Calls, Probe: false } && reference.From.Is("dart:lib/a.dart.main")).Select(reference => (reference.Name, reference.Arity ?? -1)));
    }

    /// <summary>
    /// Each name the code writes is a reference where it stands, which the analyzer binds: a call where arguments follow it, their type
    /// arguments between, a use elsewhere; a base, an interface and a mixin by the clause that names it; an operator by
    /// <c>operator</c> and its symbol, asked for and never said to be one, as a text cannot tell a comparison from a type's arguments; a name a value's dot leads to qualified as such, one after
    /// <c>super</c> as the base's. A named argument's name, a label's and a local's own declaration are read as names like any other:
    /// what they are the analyzer says.
    /// </summary>
    [Fact]
    public void EachNameTheCodeWrites_IsAReferenceWhereItStands()
    {
        const string Text = """
            class A extends B with M implements p.I {
              A() : super(1);
              void go(T given) {
                given.one()?.two = three;
                super.four();
                five<int>(-given + 1);
                this.six[0]++;
                p.Seven.eight();
              }
            }
            """;
        var extract = Read("lib/a.dart", Text);

        Assert.Equal(
            [
                "inherits B", "mixesIn M", "implements I", "calls new base", "uses T", "uses given", "uses given", "calls one value", "uses two value", "uses three", "calls four base",
                "calls five", "calls operator< probe", "uses int", "calls operator> probe", "calls operator- probe", "uses given", "calls operator+ probe",
                "uses six value", "calls operator[] probe", "uses operator[] probe", "calls operator+ probe", "uses p", "uses Seven value", "calls eight value",
            ],
            extract.References.Select(reference => $"{reference.Kind} {reference.Name}{(reference.Qualifier is { } qualifier ? " " + qualifier.Kind : null)}{(reference.Probe ? " probe" : null)}"));
        Assert.All(
            extract.References.Where(reference => reference is { Probe: false, Name: not "new" }),
            reference => Assert.Equal(reference.Name, Text.Substring(reference.At!.Value, reference.Name.Length)));
    }

    /// <summary>
    /// An import whose string its line leaves open names nothing, and is marked unread; the one after it is read. A string a line
    /// break within its value carries past its line is marked as one that takes in what follows, never its first line alone.
    /// </summary>
    [Fact]
    public void AnImportLeftOpen_NamesNothing_AndIsMarked()
    {
        var extract = Read("lib/run.dart", "import 'open.dart\nimport 'closed.dart';\n");

        Assert.Equal([(1, "a string that never closes on its line: the rest of the line is read as its text", DartReading.UnclosedOnItsLine)], extract.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Why, dynamic.Kind)));
        CodeGraphContract.Signed(new DartExtractor(), extract, "lib/run.dart");
        Assert.Equal([("closed.dart", 2)], extract.Imports.Select(import => (import.Target, import.Line)));

        var carried = Read("lib/carried.dart", "var name = 'a ${\n1} b;\nvar limit = 1;\n");

        Assert.Equal([(1, DartReading.Unclosed, true)], carried.Dynamic.Select(dynamic => (dynamic.Line, dynamic.Kind, dynamic.ReachesOn)));
    }

    /// <summary>
    /// A variable is read to its <c>;</c> whatever its value holds - a map given its types, cast, one of a conditional's branches, a
    /// function's body - and one of a record's type is a variable of its name: nothing after it is lost.
    /// </summary>
    [Fact]
    public void AVariable_IsReadToItsEnd_WhateverBracesAndTypesItsValueHolds()
    {
        var extract = Read("lib/v.dart", """
            final Map<A, Map<B, C>>? kept = debug ? <A, Map<B, C>>{} : null;
            final LinkedHashSet<A> cast = <A>{} as LinkedHashSet<A>, more = <A>{} as LinkedHashSet<A>;
            ({A start, A end})? handles;
            final run = () { return 1; }.call;
            var last = 1;
            """);

        Assert.Equal(["kept", "cast", "more", "handles", "run", "last"], extract.Nodes.Select(node => node.Name));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>How deep the depth tests nest what they read.</summary>
    private const int Deep = 5_000;

    /// <summary>A script tag on the first line is kept apart, so the declaration below it is read, and is no summary of it.</summary>
    [Fact]
    public void AScriptTag_IsKeptApart_AndNoSummary()
    {
        var main = Assert.Single(Read("bin/tool.dart", "#!/usr/bin/env dart\nvoid main() { run(); }").Nodes);

        Assert.Equal(("main", null), (main.Name, main.Summary));
    }

    /// <summary>
    /// A string's value is what Dart reads of it: a raw one's as written, a triple-quoted one's past a first line of white
    /// space alone and from the line after it, its escapes decoded - a quote, a <c>\u{...}</c>, a <c>\x</c>, a <c>\u</c> -
    /// and an interpolated one's constant parts each a literal of its own, its holes none of them.
    /// </summary>
    [Fact]
    public void AStringsValue_IsWhatDartReadsOfIt_RawTripleAndEscapedOnesAmongThem()
    {
        var extract = Read("lib/t.dart", """
            const re = r'^\d+$';
            const query = '''
            SELECT * FROM t''';
            const done = 'It\'s done';
            const codes = '\u{1F600} and \x41B';
            String show(String prefix, int id) => 'item $prefix: ${id + 1} left\nnow';
            """);

        Assert.Equal(
            [
                new LiteralRow("^\\d+$", 1, "dart:lib/t.dart.re"),
                new LiteralRow("SELECT * FROM t", 3, "dart:lib/t.dart.query"),
                new LiteralRow("It's done", 4, "dart:lib/t.dart.done"),
                new LiteralRow("\U0001F600 and AB", 5, "dart:lib/t.dart.codes"),
                new LiteralRow("item ", 6, "dart:lib/t.dart.show"),
                new LiteralRow(": ", 6, "dart:lib/t.dart.show"),
                new LiteralRow(" left\nnow", 6, "dart:lib/t.dart.show"),
            ],
            LiteralRow.Of(extract));
    }

    /// <summary>
    /// An annotation's arguments - a type's, a field's, a constructor's, a method's, an enum value's - and
    /// a parameter's default, a constructor's or a method's, are the code of what they are written on.
    /// </summary>
    [Fact]
    public void AnAnnotationsArguments_AndADefault_AreTheCodeOfTheirDeclaration()
    {
        var extract = Read("lib/user.dart", """
            import 'shapes.dart' as p;

            const kRed = 1;

            @Entity('users_table')
            class User {
              @JsonKey(name: 'user_id')
              final int id;
              @Since('since_v2') User({this.id = 0, String label = 'parameter default'});

              @Deprecated('old_show')
              String show(bool isDark, [String tone = 'method default']) {
                final both = '$prefix$id';
                final colors = {kRed: 1};
                final nested = [{kBlue: 2}];
                format(size: width as int?, name: darkColor);
                config.verbose = true;
                p.helper();
                Square.unit();
                return isDark ? darkColor : lightColor;
              }
            }

            enum Tone { @Named('warm_tone') warm, cold }
            """);

        const string Show = "dart:lib/user.dart.User.show";

        Assert.Equal(
            [
                new LiteralRow("users_table", 5, "dart:lib/user.dart.User"),
                new LiteralRow("user_id", 7, "dart:lib/user.dart.User.id"),
                new LiteralRow("since_v2", 9, "dart:lib/user.dart.User.new"),
                new LiteralRow("parameter default", 9, "dart:lib/user.dart.User.new"),
                new LiteralRow("old_show", 11, Show),
                new LiteralRow("method default", 12, Show),
                new LiteralRow("warm_tone", 24, "dart:lib/user.dart.Tone.warm"),
            ],
            LiteralRow.Of(extract));
    }

    private static FileExtract Read(string path, string text) => new DartExtractor().Extract(new CodeFileInput(path, text));

    private static ExtractNode Node(FileExtract extract, string id) => Assert.Single(extract.Nodes, node => node.Id == id);

    private static (int, int) Lines(FileExtract extract, string id) => (Node(extract, id).Start, Node(extract, id).End);

    private static (int?, int?) Arity(FileExtract extract, string id) => (Node(extract, id).MinArity, Node(extract, id).MaxArity);

    private static IEnumerable<string> Calls(FileExtract extract, string from)
        => extract.References.Where(reference => reference is { Kind: CodeEdgeKinds.Calls, Probe: false } && reference.From == from).Select(reference => reference.Name);

    /// <summary>The files linked together, each read by the implementation that claims it - Dart's or the pubspec's.</summary>
    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinker.Link([.. files.Select(file => file.Path.EndsWith("pubspec.yaml", StringComparison.Ordinal)
            ? new CodeGraphFile(file.Path, "pubspec", new PubspecExtractor().Extract(new CodeFileInput(file.Path, file.Text)))
            : new CodeGraphFile(file.Path, "dart", new DartExtractor().Extract(new CodeFileInput(file.Path, file.Text))))], TreeRoots.Any);
}
