using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>C#'s implementation, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class CSharpExtractorTests : CodeGraphExtractorContractTests<CSharpExtractor>
{
    private const string Shape = """
        // A sample.
        using System;
        using System.Collections.Generic;
        using static Shapes.Geometry;
        using Measures = Shapes.Measure;

        namespace Shapes;

        /// <summary>A figure on a plane. It has an area.</summary>
        public interface IShape
        {
            /// <summary>How large it is.</summary>
            double Area();

            string Name { get; }
        }

        /// <summary>What every <see cref="IShape"/> shares.</summary>
        public abstract class Shape : IShape
        {
            private readonly List<Point> _points = new();

            protected Shape(string name) => Name = name;

            public string Name { get; }

            public abstract double Area();

            public virtual void Draw(Canvas canvas, int times = 1)
            {
                canvas.Plot(_points.Count);
                Log(Name);
            }

            protected static void Log(string text) => Console.WriteLine(text);
        }

        public sealed class Circle : Shape
        {
            private readonly double _radius;

            public Circle(double radius) : base("circle") => _radius = radius;

            public Circle() : this(1) { }

            public override double Area() => Square(_radius) * Math.PI;

            public override void Draw(Canvas canvas, int times = 1)
            {
                base.Draw(canvas, times);
                var copy = new Circle(_radius);
                copy.Draw(canvas);
                Measures.Of(this);
            }
        }
        """;

    private const string Geometry = """
        namespace Shapes
        {
            /// <summary>
            /// Sums every shape uses.
            /// More of them later.
            /// </summary>
            public static class Geometry
            {
                public static double Square(double value) => value * value;

                public static double Twice(this double value, params double[] more) => value * 2;
            }

            public static class Measure
            {
                public static double Of(IShape shape) => shape.Area();
            }

            public struct Point : IEquatable<Point>
            {
                public int X, Y;

                public bool Equals(Point other) => X == other.X;
            }

            public class Canvas
            {
                public void Plot(int count)
                {
                }

                public event EventHandler? Drawn;

                public int this[int at] => at;

                public static Canvas operator +(Canvas left, Canvas right) => left;

                public static implicit operator int(Canvas canvas) => 0;

                static Canvas()
                {
                }

                ~Canvas()
                {
                }
            }

            public delegate void Painted(Canvas canvas);

            public enum Color
            {
                Red = 1,
                Green,
            }
        }
        """;

    private const string Usings = """
        global using Shapes;
        global using Figure = Shapes.Shape;
        """;

    private const string Reads = """
        namespace Reads;

        /// <summary>What a shape is to the report.</summary>
        public enum Kind
        {
            One,
            Two,
        }

        public static class Table
        {
            public const string Greeting = "hello world";

            public static int Count;
        }

        public class Reader
        {
            private int own;

            public int Take()
            {
                var local = 4;
                Table.Count = local + own;
                Kind chosen = Kind.One;
                string named = nameof(Reader);
                var text = Table.Greeting + " padding " + $"a {Table.Count} part";
                return text.Length + (int)chosen;
            }
        }
        """;

    private const string Tests = """
        using Xunit;

        namespace Shapes.Tests;

        public class CircleTests
        {
            [Fact]
            public void AreaGrows()
            {
                var circle = new Circle(2);
                Assert.True(circle.Area() > 3);
            }

            [Theory]
            [InlineData(1)]
            public void Draws(int times)
            {
                Circle circle = new();
                circle.Draw(new Canvas(), times);
            }

            private static void Check(Figure figure)
            {
            }
        }
        """;

    private const string Program = """
        using System.Reflection;

        var shape = new Circle(3);
        Report(shape);
        dynamic loose = shape;
        loose.Spin();
        Func<int, int> twice = n => n * 2;
        twice(4);
        typeof(Circle).GetMethod("Area");
        Activator.CreateInstance(typeof(Circle));

        static void Report(IShape figure) => System.Console.WriteLine(figure.Area());

        namespace App
        {
            partial class Holder<T> where T : IShape
            {
                public T? Value { get; set; }

                partial void Changed();

                public Holder(T value)
                {
                    Value = value;
                    value.Area();
                }
            }

            partial class Holder<T>
            {
                partial void Changed() { }
            }

            static class Areas
            {
                public static double Square(double side) => side;
            }
        }
        """;

    private const string Extras = """
        using Kinds = Shapes;

        namespace Shapes;

        /// <summary>Ways to say what a shape is.</summary>
        public static class Describing
        {
            public static string Describe(this IShape shape, string? prefix = null) => prefix + shape.Name;

            public static T Echo<T>(this T value) where T : IShape => value;
        }

        public record Label(string Text, int Size = 1) : IComparable<Label>
        {
            public int CompareTo(Label? other) => Size.CompareTo(other?.Size ?? 0);
        }

        public sealed partial class Board(Canvas canvas) : IDisposable
        {
            public static Board Instance { get; } = new(new Canvas());

            private Circle Pin { get; } = new();

            public Canvas Surface => canvas;

            public event EventHandler? Changed { add { } remove { } }

            void IDisposable.Dispose() => Surface.Plot(0);

            public static Board operator checked -(Board board) => board;

            public string Show(Circle circle)
            {
                var text = circle.Describe();
                Pin.Draw(Surface);
                Board.Instance.Surface.Plot(1);
                Board.Instance.Count(2);
                Kinds.Measure.Of(circle);
                foreach (Label label in Labels()) { _ = label.Text; }
                try { Plot(); } catch (InvalidOperationException failure) when (failure.Data is { }) { }
                var found = from item in Labels() where item.Size > 0 select item.Text;
                return circle is Circle { Name: { } named } ? named : text;
            }

            private static IEnumerable<Label> Labels() => [];

            private void Plot() => Surface.Plot(2);
        }

        public static class Ext
        {
            extension(Board board)
            {
                public int Count(int scale) => board.Surface.GetHashCode() + scale;

                public bool Empty => true;
            }
        }
        """;

    private const string Affected = """
        #if NETFRAMEWORK
        using System.Web;
        #endif
        using System.Reflection;
        using Xunit;

        [assembly: CollectionBehavior(DisableTestParallelization = true)]

        namespace Shapes.Tests;

        [CollectionDefinition(Named)]
        public class BoardCollection : ICollectionFixture<BoardFixture>
        {
            public const string Named = "Boards";
        }

        public sealed class BoardFixture : IDisposable
        {
            public string Source { get; } = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "src", "Shapes", $"{nameof(Shape)}.cs"));

            public void Dispose() => Assembly.Load("Shapes");
        }

        [Collection(BoardCollection.Named), Trait("Kind", "board")]
        public abstract class BoardCase<T>
        {
            public static IEnumerable<object[]> Rows() => Directory.GetFiles("src/" + "Shapes", "*.cs").Select(file => new object[] { file });

            [Theory(DisplayName = "Draws each board"), MemberData("Rows")]
            public void DrawsEach(string file) => Assert.Empty(typeof(T).GetProperties());
        }
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("tools/app.cs", "#!/usr/bin/env dotnet\n#:project ../src/Shapes/Shapes.csproj\n#:package Some.Package@1.0.0\n\nusing Shapes;\n\nConsole.WriteLine(new Circle(1).Area());\n")
        {
            Nodes = [new("msbuild:tools/app.cs", CodeNodeKinds.Project, (1, 7)), new("csharp:tools/app.cs:Program.<Main>$(string[])", CodeNodeKinds.Member, (7, 7))],
        },
        new("src/Reads.cs", Reads)
        {
            Nodes =
            [
                new("csharp:Reads", CodeNodeKinds.Namespace, (1, 30)),
                new("csharp:Reads.Kind", CodeNodeKinds.Type, (4, 8)),
                new("csharp:Reads.Kind.One", CodeNodeKinds.Member, (6, 6)),
                new("csharp:Reads.Kind.Two", CodeNodeKinds.Member, (7, 7)),
                new("csharp:Reads.Table", CodeNodeKinds.Type, (10, 15)),
                new("csharp:Reads.Table.Greeting", CodeNodeKinds.Member, (12, 12)),
                new("csharp:Reads.Table.Count", CodeNodeKinds.Member, (14, 14)),
                new("csharp:Reads.Reader", CodeNodeKinds.Type, (17, 30)),
                new("csharp:Reads.Reader.own", CodeNodeKinds.Member, (19, 19)),
                new("csharp:Reads.Reader.Take()", CodeNodeKinds.Member, (21, 29)),
            ],
            Edges =
            [
                // A static field written through its type, and the type's own field read bare: uses, exact.
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Table.Count", CodeEdgeKinds.Uses, 24, CodeConfidences.Exact),
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Reader.own", CodeEdgeKinds.Uses, 24, CodeConfidences.Exact),

                // An enum member read through its enum.
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Kind.One", CodeEdgeKinds.Uses, 25, CodeConfidences.Exact),

                // A nameof names without reading: a use of what it names, here the type itself.
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Reader", CodeEdgeKinds.Uses, 26, CodeConfidences.Exact),

                // A constant read through its type, and one inside an interpolation's hole.
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Table.Greeting", CodeEdgeKinds.Uses, 27, CodeConfidences.Exact),
                new("csharp:Reads.Reader.Take()", "csharp:Reads.Table.Count", CodeEdgeKinds.Uses, 27, CodeConfidences.Exact),
            ],
        },
        new("src/Shapes/Extras.cs", Extras)
        {
            Nodes =
            [
                new("csharp:Shapes.Describing.Describe(IShape,string?)", CodeNodeKinds.Member, (8, 8)),
                new("csharp:Shapes.Describing.Echo`1(T)", CodeNodeKinds.Member, (10, 10)),
                new("csharp:Shapes.Label", CodeNodeKinds.Type, (13, 16)),
                new("csharp:Shapes.Board", CodeNodeKinds.Type, (18, 48)),
                new("csharp:Shapes.Board.Changed", CodeNodeKinds.Member, (26, 26)),
                new("csharp:Shapes.Board.IDisposable.Dispose()", CodeNodeKinds.Member, (28, 28)),
                new("csharp:Shapes.Board.operator checked -(Board)", CodeNodeKinds.Member, (30, 30)),
                new("csharp:Shapes.Board.Show(Circle)", CodeNodeKinds.Member, (32, 43)),
                new("csharp:Shapes.Ext", CodeNodeKinds.Type, (50, 58)),
                new("csharp:Shapes.Ext.extension(Board).Count(int)", CodeNodeKinds.Member, (54, 54)),
                new("csharp:Shapes.Ext.extension(Board).Empty", CodeNodeKinds.Member, (56, 56)),
            ],
            Edges =
            [
                // An extension of a type, called on a value of a type built on it.
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Describing.Describe(IShape,string?)", CodeEdgeKinds.Calls, 34, CodeConfidences.Unique),
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Circle.Draw(Canvas,int)", CodeEdgeKinds.Calls, 35, CodeConfidences.Exact),

                // A chain of values from a type, each through the type the one before is declared with.
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Canvas.Plot(int)", CodeEdgeKinds.Calls, 36, CodeConfidences.Exact),
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Ext.extension(Board).Count(int)", CodeEdgeKinds.Calls, 37, CodeConfidences.Unique),

                // An alias at the head of a dotted name.
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Measure.Of(IShape)", CodeEdgeKinds.Calls, 38, CodeConfidences.Exact),
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Label", CodeEdgeKinds.References, 39, CodeConfidences.Exact),
                new("csharp:Shapes.Board.Show(Circle)", "csharp:Shapes.Board.Plot()", CodeEdgeKinds.Calls, 40, CodeConfidences.Exact),
                new("csharp:Shapes.Board.Pin", "csharp:Shapes.Circle", CodeEdgeKinds.Instantiates, 22, CodeConfidences.Exact),
                new("csharp:Shapes.Board.Instance", "csharp:Shapes.Board", CodeEdgeKinds.Instantiates, 20, CodeConfidences.Exact),
                new("csharp:Shapes.Board.IDisposable.Dispose()", "csharp:Shapes.Canvas.Plot(int)", CodeEdgeKinds.Calls, 28, CodeConfidences.Exact),
                new("csharp:Shapes.Ext.extension(Board).Count(int)", "csharp:Shapes.Board", CodeEdgeKinds.References, 52, CodeConfidences.Exact),
                new("file:src/Shapes/Extras.cs", "csharp:Shapes", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
            ],
        },
        new("src/Shapes/Shape.cs", Shape)
        {
            Nodes =
            [
                new("csharp:Shapes", CodeNodeKinds.Namespace, (7, 55)),
                new("csharp:Shapes.IShape", CodeNodeKinds.Type, (10, 16)),
                new("csharp:Shapes.IShape.Area()", CodeNodeKinds.Member, (13, 13)),
                new("csharp:Shapes.Shape", CodeNodeKinds.Type, (19, 36)),
                new("csharp:Shapes.Shape._points", CodeNodeKinds.Member, (21, 21)),
                new("csharp:Shapes.Shape.Shape(string)", CodeNodeKinds.Member, (23, 23)),
                new("csharp:Shapes.Shape.Draw(Canvas,int)", CodeNodeKinds.Member, (29, 33)),
                new("csharp:Shapes.Circle", CodeNodeKinds.Type, (38, 55)),
                new("csharp:Shapes.Circle.Circle()", CodeNodeKinds.Member, (44, 44)),
                new("csharp:Shapes.Circle.Draw(Canvas,int)", CodeNodeKinds.Member, (48, 54)),
            ],
            Edges =
            [
                new("csharp:Shapes", "csharp:Shapes.Circle", CodeEdgeKinds.Contains, 38, CodeConfidences.Exact),
                new("csharp:Shapes.Shape", "csharp:Shapes.IShape", CodeEdgeKinds.Implements, 19, CodeConfidences.Exact),
                new("csharp:Shapes.Circle", "csharp:Shapes.Shape", CodeEdgeKinds.Inherits, 38, CodeConfidences.Exact),
                new("csharp:Shapes.Shape._points", "csharp:Shapes.Point", CodeEdgeKinds.References, 21, CodeConfidences.Exact),
                new("csharp:Shapes.Shape.Draw(Canvas,int)", "csharp:Shapes.Canvas.Plot(int)", CodeEdgeKinds.Calls, 31, CodeConfidences.Exact),
                new("csharp:Shapes.Shape.Draw(Canvas,int)", "csharp:Shapes.Shape.Log(string)", CodeEdgeKinds.Calls, 32, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Circle(double)", "csharp:Shapes.Shape.Shape(string)", CodeEdgeKinds.Calls, 42, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Circle()", "csharp:Shapes.Circle.Circle(double)", CodeEdgeKinds.Calls, 44, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Area()", "csharp:Shapes.Shape.Area()", CodeEdgeKinds.Overrides, 46, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Area()", "csharp:Shapes.Geometry.Square(double)", CodeEdgeKinds.Calls, 46, CodeConfidences.Unique),
                new("csharp:Shapes.Circle.Draw(Canvas,int)", "csharp:Shapes.Shape.Draw(Canvas,int)", CodeEdgeKinds.Calls, 50, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Draw(Canvas,int)", "csharp:Shapes.Circle", CodeEdgeKinds.Instantiates, 51, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Draw(Canvas,int)", "csharp:Shapes.Circle.Draw(Canvas,int)", CodeEdgeKinds.Calls, 52, CodeConfidences.Exact),
                new("csharp:Shapes.Circle.Draw(Canvas,int)", "csharp:Shapes.Measure.Of(IShape)", CodeEdgeKinds.Calls, 53, CodeConfidences.Exact),
                new("csharp:Shapes.IShape.Area()", "csharp:Shapes.Circle.Area()", CodeEdgeKinds.Dispatches, 46, CodeConfidences.Exact),
                new("csharp:Shapes.IShape.Name", "csharp:Shapes.Shape.Name", CodeEdgeKinds.Dispatches, 25, CodeConfidences.Exact),
                new("file:src/Shapes/Shape.cs", "csharp:Shapes.Geometry", CodeEdgeKinds.Imports, 4, CodeConfidences.Exact),
                new("file:src/Shapes/Shape.cs", "csharp:Shapes.Measure", CodeEdgeKinds.Imports, 5, CodeConfidences.Exact),
            ],
        },
        new("src/Shapes/Geometry.cs", Geometry)
        {
            Nodes =
            [
                new("csharp:Shapes", CodeNodeKinds.Namespace, (1, 56)),
                new("csharp:Shapes.Geometry.Twice(double,double[])", CodeNodeKinds.Member, (11, 11)),
                new("csharp:Shapes.Point.X", CodeNodeKinds.Member, (21, 21)),
                new("csharp:Shapes.Point.Y", CodeNodeKinds.Member, (21, 21)),
                new("csharp:Shapes.Canvas", CodeNodeKinds.Type, (26, 47)),
                new("csharp:Shapes.Canvas.Drawn", CodeNodeKinds.Member, (32, 32)),
                new("csharp:Shapes.Canvas.this[int]", CodeNodeKinds.Member, (34, 34)),
                new("csharp:Shapes.Canvas.operator +(Canvas,Canvas)", CodeNodeKinds.Member, (36, 36)),
                new("csharp:Shapes.Canvas.implicit operator int(Canvas)", CodeNodeKinds.Member, (38, 38)),
                new("csharp:Shapes.Canvas.static Canvas()", CodeNodeKinds.Member, (40, 42)),
                new("csharp:Shapes.Canvas.~Canvas()", CodeNodeKinds.Member, (44, 46)),
                new("csharp:Shapes.Painted", CodeNodeKinds.Type, (49, 49)),
                new("csharp:Shapes.Color", CodeNodeKinds.Type, (51, 55)),
                new("csharp:Shapes.Color.Green", CodeNodeKinds.Member, (54, 54)),
            ],
            Edges =
            [
                new("csharp:Shapes.Measure.Of(IShape)", "csharp:Shapes.IShape.Area()", CodeEdgeKinds.Calls, 16, CodeConfidences.Exact),
                new("csharp:Shapes.Painted", "csharp:Shapes.Canvas", CodeEdgeKinds.References, 49, CodeConfidences.Exact),
            ],
        },
        new("src/Shapes/Usings.cs", Usings)
        {
            Edges =
            [
                new("file:src/Shapes/Usings.cs", "csharp:Shapes", CodeEdgeKinds.Imports, 1, CodeConfidences.Exact),
                new("file:src/Shapes/Usings.cs", "csharp:Shapes.Shape", CodeEdgeKinds.Imports, 2, CodeConfidences.Exact),
            ],
        },
        new("tests/Shapes.Tests/CircleTests.cs", Tests)
        {
            Nodes =
            [
                new("csharp:Shapes.Tests", CodeNodeKinds.Namespace, (3, 25)),
                new("csharp:Shapes.Tests.CircleTests.AreaGrows()", CodeNodeKinds.Member, (7, 12)),
                new("csharp:Shapes.Tests.CircleTests.Draws(int)", CodeNodeKinds.Member, (14, 20)),
            ],
            Edges =
            [
                new("csharp:Shapes.Tests.CircleTests.AreaGrows()", "csharp:Shapes.Circle", CodeEdgeKinds.Instantiates, 10, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.CircleTests.AreaGrows()", "csharp:Shapes.Circle.Area()", CodeEdgeKinds.Calls, 11, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.CircleTests.AreaGrows()", "csharp:Shapes.Circle.Area()", CodeEdgeKinds.Tests, 11, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.CircleTests.Draws(int)", "csharp:Shapes.Circle.Draw(Canvas,int)", CodeEdgeKinds.Tests, 19, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.CircleTests.Draws(int)", "csharp:Shapes.Canvas", CodeEdgeKinds.Instantiates, 19, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.CircleTests.Check(Figure)", "csharp:Shapes.Shape", CodeEdgeKinds.References, 22, CodeConfidences.Exact),
            ],
        },
        new("tests/Shapes.Tests/BoardCase.cs", Affected)
        {
            Nodes =
            [
                new("csharp:tests/Shapes.Tests/BoardCase.cs:[assembly]", CodeNodeKinds.Member, (7, 7)),
                new("csharp:Shapes.Tests.BoardCollection", CodeNodeKinds.Type, (11, 15)),
                new("csharp:Shapes.Tests.BoardCollection.BoardCollection.Named", CodeNodeKinds.Member, (11, 11)),
                new("csharp:Shapes.Tests.BoardCollection.\"Boards\"", CodeNodeKinds.Member, (11, 11)),
                new("csharp:Shapes.Tests.BoardCase`1", CodeNodeKinds.Type, (24, 31)),
                new("csharp:Shapes.Tests.BoardCase`1.DrawsEach(string)", CodeNodeKinds.Member, (29, 30)),
            ],
            Edges =
            [
                // A collection by each name it is found by, its definition's type and what that is made with, each name after the first by that.
                new("csharp:Shapes.Tests.BoardCase`1", "csharp:Shapes.Tests.BoardCollection.BoardCollection.Named", CodeEdgeKinds.Uses, 24, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardCase`1", "csharp:Shapes.Tests.BoardCollection.\"Boards\"", CodeEdgeKinds.Uses, 24, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardCase`1", "csharp:Shapes.Tests.BoardCollection", CodeEdgeKinds.References, 24, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardCollection.\"Boards\"", "csharp:Shapes.Tests.BoardCollection", CodeEdgeKinds.References, 11, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardCollection.\"Boards\"", "csharp:Shapes.Tests.BoardCollection.BoardCollection.Named", CodeEdgeKinds.References, 11, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardCollection.BoardCollection.Named", "csharp:Shapes.Tests.BoardFixture", CodeEdgeKinds.References, 12, CodeConfidences.Exact),

                // Where a theory's cases are, by a string; a file its fixture joins to the folder the program runs from - no folder
                // the reader binds to the tree, so what it may name is a doubt - and a directory they list.
                new("csharp:Shapes.Tests.BoardCase`1.DrawsEach(string)", "csharp:Shapes.Tests.BoardCase`1.Rows()", CodeEdgeKinds.Uses, 29, CodeConfidences.Exact),
                new("csharp:Shapes.Tests.BoardFixture.Source", "file:src/Shapes/Shape.cs", CodeEdgeKinds.Reads, 19, CodeConfidences.Doubted),
                new("csharp:Shapes.Tests.BoardCase`1.Rows()", "files:src/Shapes/*.cs", CodeEdgeKinds.Reads, 27, CodeConfidences.Unique),
            ],
        },
        new("src/App/Program.cs", Program)
        {
            Nodes =
            [
                new("csharp:src/App/Program.cs:Program", CodeNodeKinds.Type, (3, 12)),
                new("csharp:src/App/Program.cs:Program.<Main>$(string[])", CodeNodeKinds.Member, (3, 12)),
                new("csharp:App.Holder`1", CodeNodeKinds.Type, (16, 32)),
                new("csharp:App.Holder`1.Changed()", CodeNodeKinds.Member, (20, 20)),
                new("csharp:App.Holder`1.Changed()~2", CodeNodeKinds.Member, (31, 31)),
            ],
            Edges =
            [
                new("csharp:src/App/Program.cs:Program.<Main>$(string[])", "csharp:Shapes.Circle", CodeEdgeKinds.Instantiates, 3, CodeConfidences.Unique),
                new("csharp:src/App/Program.cs:Program.<Main>$(string[]).<Report>", "csharp:Shapes.IShape.Area()", CodeEdgeKinds.Calls, 12, CodeConfidences.Exact),
                new("csharp:App.Holder`1", "csharp:Shapes.IShape", CodeEdgeKinds.References, 16, CodeConfidences.Unique),
                new("csharp:App.Holder`1", "csharp:App.Holder`1.Changed()~2", CodeEdgeKinds.Contains, 31, CodeConfidences.Exact),
                new("csharp:App.Holder`1.Changed()", "csharp:App.Holder`1.Changed()~2", CodeEdgeKinds.Declares, 20, CodeConfidences.Unique),
            ],
        },
    ];

    /// <summary>
    /// 0.7.2 read C# at 4, 0.8.1 at 26 and 0.8.3 at 28; every reading since, unreleased, is held in 29 (<see cref="CSharpExtractor.Version"/>), its extracts
    /// named by it: a graph a build of either stored names extracts no sync takes for this reading's, so each of its C# files is
    /// read and bound again, as a raised version reads its files again
    /// (<see cref="CodebaseGraphServiceTests.ARaisedVersion_ReadsItsFilesAgain_AndNoOther"/>). Red with the version left at 28,
    /// or at any version but 29.
    /// </summary>
    [Fact]
    public void ItsReadingSinceTheLastRelease_IsTwentyNine_SoWhatAReleaseStoredIsReadAgain()
    {
        const string Blob = "0123456789abcdef0123456789abcdef01234567";
        var version = new CSharpExtractor().Version;

        Assert.Equal(29, version);
        Assert.All((int[])[4, 26, 28], released => Assert.NotEqual(CodeGraphIds.ExtractName(Blob, "src/App.cs", CSharpExtractor.Name, released), CodeGraphIds.ExtractName(Blob, "src/App.cs", CSharpExtractor.Name, version)));
    }

    /// <summary>
    /// A declaration's signature - its header on one line, its attributes left out - its summary, the line its body opens
    /// on, its modifiers, the arguments a call of it takes and its marks are what an agent is served before its body.
    /// </summary>
    [Fact]
    public void ADeclaration_KnowsItsSignature_ItsSummary_ItsBody_ItsArity_AndItsMarks()
    {
        var nodes = Fixtures.SelectMany(fixture => Extractor.Extract(new CodeFileInput(fixture.Path, fixture.Text)).Nodes).GroupBy(node => node.Id).ToDictionary(group => group.Key, group => group.First());

        var shape = nodes["csharp:Shapes.IShape"];
        Assert.Equal(("interface", "A figure on a plane.", 11, "public interface IShape", "Shapes", "csharp:Shapes"), (shape.SubKind, shape.Summary, shape.BodyStart, shape.Signature, shape.Scope, shape.Parent));

        // A reference in the documentation reads as what it names; a summary over lines is one line, its first sentence.
        Assert.Equal("What every IShape shares.", nodes["csharp:Shapes.Shape"].Summary);
        Assert.Equal("Sums every shape uses.", nodes["csharp:Shapes.Geometry"].Summary);

        var draw = nodes["csharp:Shapes.Circle.Draw(Canvas,int)"];
        Assert.Equal(("method", "public override void Draw(Canvas canvas, int times = 1)", 49, 1, 2, "Draw", "Shapes.Circle.Draw"), (draw.SubKind, draw.Signature, draw.BodyStart, draw.MinArity, draw.MaxArity, draw.Name, draw.Qualified));
        Assert.Equal(["public", "override"], draw.Modifiers);

        // An extension method is called on its first argument too; a params list has no most.
        Assert.Equal((0, null), (nodes["csharp:Shapes.Geometry.Twice(double,double[])"].MinArity, nodes["csharp:Shapes.Geometry.Twice(double,double[])"].MaxArity));

        // A member with no body that is abstract, an interface's or a partial method's declaring half is a prototype; an
        // automatic property, whose body the compiler writes, is not.
        Assert.True(nodes["csharp:Shapes.IShape.Area()"].Prototype);
        Assert.True(nodes["csharp:Shapes.IShape.Name"].Prototype);
        Assert.True(nodes["csharp:Shapes.Shape.Area()"].Prototype);
        Assert.False(nodes["csharp:Shapes.Shape.Name"].Prototype);
        Assert.True(nodes["csharp:App.Holder`1.Changed()"].Prototype);
        Assert.False(nodes["csharp:App.Holder`1.Changed()~2"].Prototype);

        Assert.True(nodes["csharp:Shapes.Tests.CircleTests.AreaGrows()"].Test);
        Assert.True(nodes["csharp:Shapes.Tests.CircleTests.Draws(int)"].Test);
        Assert.False(nodes["csharp:Shapes.Tests.CircleTests.Check(Figure)"].Test);

        // Each variable of one declaration is a node over the declaration's lines.
        Assert.Equal(("field", "public int Y"), (nodes["csharp:Shapes.Point.Y"].SubKind, nodes["csharp:Shapes.Point.Y"].Signature));
        Assert.Equal(("constant", "Red = 1"), (nodes["csharp:Shapes.Color.Red"].SubKind, nodes["csharp:Shapes.Color.Red"].Signature));
        Assert.Equal(("constructor", "static Canvas"), (nodes["csharp:Shapes.Canvas.static Canvas()"].SubKind, nodes["csharp:Shapes.Canvas.static Canvas()"].Name));

        // A field, a property, an event and a constant say the type their value is declared with - none for a type
        // parameter's - and an extension the type it extends: a constrained type parameter's constraint.
        Assert.Equal(["Circle", "Canvas", "EventHandler", "Color"], new[] { "csharp:Shapes.Board.Pin", "csharp:Shapes.Board.Surface", "csharp:Shapes.Board.Changed", "csharp:Shapes.Color.Red" }.Select(id => nodes[id].ValueType));
        Assert.Null(nodes["csharp:App.Holder`1.Value"].ValueType);
        Assert.Equal(["IShape", "IShape", "Board", "Board", null], new[] { "csharp:Shapes.Describing.Describe(IShape,string?)", "csharp:Shapes.Describing.Echo`1(T)", "csharp:Shapes.Ext.extension(Board).Count(int)", "csharp:Shapes.Ext.extension(Board).Empty", "csharp:Shapes.Geometry.Square(double)" }.Select(id => nodes[id].Extends));
        Assert.Equal((1, 2), (nodes["csharp:Shapes.Ext.extension(Board).Count(int)"].MinArity, nodes["csharp:Shapes.Ext.extension(Board).Count(int)"].MaxArity));
        Assert.Equal(("delegate", null), (nodes["csharp:Shapes.Painted"].SubKind, nodes["csharp:Shapes.Painted"].BodyStart));

        // Statements at the file's top are the method the compiler makes of them, of the type it makes to hold it.
        Assert.Equal(("<Main>$", "Program.<Main>$", "Program", "csharp:src/App/Program.cs:Program"), (nodes["csharp:src/App/Program.cs:Program.<Main>$(string[])"].Name, nodes["csharp:src/App/Program.cs:Program.<Main>$(string[])"].Qualified, nodes["csharp:src/App/Program.cs:Program.<Main>$(string[])"].Scope, nodes["csharp:src/App/Program.cs:Program.<Main>$(string[])"].Parent));
    }

    /// <summary>
    /// A using is an import of a scope - a namespace, the type of a <c>using static</c>, an alias's target reached through
    /// its prefix - and a <c>global</c> one an import every C# file has; each namespace a declaration opens is a scope
    /// inside the one before it.
    /// </summary>
    [Fact]
    public void Usings_AreImportsOfScopes_AnAliasThroughItsPrefix_AndAGlobalOneEveryFiles()
    {
        var shape = Extractor.Extract(new CodeFileInput("src/Shapes/Shape.cs", Shape));
        var usings = Extractor.Extract(new CodeFileInput("src/Shapes/Usings.cs", Usings));
        var tests = Extractor.Extract(new CodeFileInput("tests/Shapes.Tests/CircleTests.cs", Tests));

        Assert.Equal(
            [("System", null, false), ("System.Collections.Generic", null, false), ("Shapes.Geometry", null, false), ("Shapes.Measure", "Measures", false)],
            shape.Imports.Select(import => (import.Target, import.Prefix, import.Global)));
        Assert.All(shape.Imports, import => Assert.Equal(CodeImportForms.Scope, import.Form));
        Assert.Equal([("Shapes", null, true), ("Shapes.Shape", "Figure", true)], usings.Imports.Select(import => (import.Target, import.Prefix, import.Global)));
        Assert.Empty(usings.Nodes);

        Assert.Equal([("Shapes", null), ("Shapes.Tests", "Shapes"), ("Shapes.Tests.CircleTests", "Shapes.Tests")], tests.Scopes.Select(scope => (scope.Name.Whole(), scope.Parent)));
        Assert.All(tests.Scopes, scope => Assert.True(scope.Open));
    }

    /// <summary>
    /// A call is its name, its arguments and what its receiver is: <c>this</c>, <c>base</c>, the type a variable,
    /// parameter, field or property is declared with, a name written as a type's is; else a value of no said type - by
    /// its name where it is one, a field's chain of members by their names, a variable's by its type and the names after
    /// it, as the extract writes them - and never an unqualified call, which is looked for in the scopes it is written in.
    /// A local function, <c>nameof</c> and a value
    /// of a type parameter's type are no call of a declared member. A call on what another call returns is made after it.
    /// </summary>
    [Fact]
    public void ACall_IsQualifiedByWhatItsReceiverIs_WhereTheFileSays()
    {
        const string Text = """
            class Box<T>
            {
                private readonly Store _store = new();
                public Shelf Top { get; set; }

                void Run(Crate crate, T item)
                {
                    this.Mine();
                    base.Theirs();
                    crate.Open(1, 2);
                    _store.Save();
                    Top.Lift();
                    this._store.Load();
                    var made = new Truck();
                    made.Drive();
                    var found = Find();
                    found.Unknown();
                    other.Something();
                    Helpers.Static.Call();
                    string.Join(",", "a");
                    List<int>.Empty();
                    crate?.Close();
                    ((Shelf)found).Turn();
                    new Truck().Honk();
                    item.Shake();
                    Local();
                    nameof(Run);
                    Generic<int>();
                    var apply = (Crate c) => c.Seal();
                    this.Inherited.Go();
                    _store.Inner.Go();
                    crate.Lid.Open();
                    Cache.Instance.Get();
                    Find().Then();
                    void Local() { }
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("Box.cs", Text));
        var calls = extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls)
            .Select(reference => (reference.Name, reference.Arity, reference.Qualifier?.Kind, extract.Written(reference.Qualifier))).ToList();

        Assert.Equal(
            [
                ("Mine", 0, CodeQualifierKinds.This, null),
                ("Theirs", 0, CodeQualifierKinds.Base, null),
                ("Open", 2, CodeQualifierKinds.Type, "Crate"),
                ("Save", 0, CodeQualifierKinds.Type, "Store"),
                ("Lift", 0, CodeQualifierKinds.Type, "Shelf"),
                ("Load", 0, CodeQualifierKinds.Type, "Store"),
                ("Drive", 0, CodeQualifierKinds.Type, "Truck"),
                ("Find", 0, null, null),
                ("Unknown", 0, CodeQualifierKinds.Value, null),
                ("Something", 0, CodeQualifierKinds.Value, "other"),
                ("Call", 0, CodeQualifierKinds.Named, "Helpers.Static"),
                ("Join", 2, CodeQualifierKinds.Type, "string"),
                ("Empty", 0, CodeQualifierKinds.Type, "List`1"),
                ("Close", 0, CodeQualifierKinds.Type, "Crate"),
                ("Turn", 0, CodeQualifierKinds.Type, "Shelf"),
                ("Honk", 0, CodeQualifierKinds.Type, "Truck"),
                ("Shake", 0, CodeQualifierKinds.Value, null),
                ("Local", 0, CodeQualifierKinds.Own, "csharp:Box`1.Run(Crate,T).<Local>"),
                ("Generic", 0, null, null),
                ("Seal", 0, CodeQualifierKinds.Type, "Crate"),
                ("Go", 0, CodeQualifierKinds.Value, "Inherited"),
                ("Go", 0, CodeQualifierKinds.Value, "_store.Inner"),
                ("Open", 0, CodeQualifierKinds.Value, "Crate.Lid"),
                ("Get", 0, CodeQualifierKinds.Named, "Cache.Instance"),
                ("Find", 0, null, null),
                ("Then", 0, CodeQualifierKinds.Value, null),
            ],
            calls);
    }

    /// <summary>
    /// Each delegate a member's code makes is a node of its own, however the code names it: a local function named as the
    /// first lambda's place names it (<c>lambda1</c>), and two local functions of one name in blocks side by side, each one
    /// node - the name it is given, then its place among those that share it - and each call of one is of the one its scope
    /// declares. One id for two would make them one declaration in parts, a change of either reaching every caller of both.
    /// </summary>
    [Fact]
    public void EachDelegateAMemberMakes_IsANodeOfItsOwn_HoweverTheCodeNamesIt()
    {
        const string Text = """
            class Jobs
            {
                void Run()
                {
                    System.Action first = () => lambda1();
                    void lambda1() { }
                    { void Step() { } Step(); }
                    { void Step() { } Step(); }
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("Jobs.cs", Text));

        Assert.Equal(
            [
                ("csharp:Jobs.Run().<lambda1>", "<lambda1>"),
                ("csharp:Jobs.Run().<lambda1>2", "<lambda1>2"),
                ("csharp:Jobs.Run().<Step>", "<Step>"),
                ("csharp:Jobs.Run().<Step>2", "<Step>2"),
            ],
            extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Delegate).Select(node => (node.Id.Whole(), node.Name)));
        Assert.Equal(
            [
                ("csharp:Jobs.Run().<lambda1>", "csharp:Jobs.Run().<lambda1>2"),
                ("csharp:Jobs.Run()", "csharp:Jobs.Run().<Step>"),
                ("csharp:Jobs.Run()", "csharp:Jobs.Run().<Step>2"),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls && reference.Qualifier?.Kind == CodeQualifierKinds.Own)
                .Select(reference => (reference.From.Whole(), extract.Written(reference.Qualifier))));
    }

    /// <summary>
    /// A receiver whose own expression says its type is a value of that type: a <c>typeof</c> and what <c>GetType()</c> gives,
    /// a type's description; a literal, of the language's own type. What a call returns, where nothing it is written with can
    /// make it a type of the repository's - a call by a name given no type arguments, on a type written with none or on a
    /// name, given nothing but values of the language's own types, an <c>out</c> variable and a discard among them - is a link
    /// to that call, read through a variable of no said type given it and through one an <c>is</c>'s pattern declares; a call
    /// on a type written with type arguments, one given type arguments and one given what another call returns is none. An
    /// extension on a type parameter no type constrains, or on an array, extends <c>object</c>; and the file binds a value's
    /// members as C# does.
    /// </summary>
    [Fact]
    public void AReceiver_IsTypedByWhatItsExpressionSays_AndWhatACallReturnsIsLinkedToIt()
    {
        const string Text = """
            static class Loud
            {
                public static void Also<T>(this T value) { }
                public static void Each(this int[] values) { }
                public static void Kept<T>(this T value) where T : Crate { }
            }

            class Use
            {
                void Go(string path, List<int> numbers, Crate crate)
                {
                    _ = typeof(Use).Described;
                    _ = GetType().Kind;
                    _ = "text".Size;
                    _ = Guid.NewGuid().Made;
                    var held = new DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: true);
                    _ = held.Full;
                    if (new DirectoryInfo(path).ResolveLinkTarget(true) is { } target) { _ = target.Tested; }
                    _ = crate.Open(path, out var count, out _).Opened;
                    _ = numbers.Find(1).Listed;
                    _ = Enumerable.Empty<int>().Typed;
                    _ = Path.Combine(Path.GetTempPath(), "x").Nested;
                }
            }
            """;
        string[] read = ["Described", "Kind", "Size", "Made", "Full", "Tested", "Opened", "Listed", "Typed", "Nested"];

        var extract = Extractor.Extract(new CodeFileInput("Use.cs", Text));
        var uses = extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses && read.Contains(reference.Name, StringComparer.Ordinal))
            .Select(reference => (reference.Name, reference.Qualifier?.Kind, extract.Written(reference.Qualifier), reference.Qualifier?.Link is { } link ? $"{extract.References[link].Kind} {extract.References[link].Name}" : null))
            .ToList();

        Assert.Equal(
            [
                ("Described", CodeQualifierKinds.Type, "System.Type", null),
                ("Kind", CodeQualifierKinds.Type, "System.Type", null),
                ("Size", CodeQualifierKinds.Type, "string", null),
                ("Made", CodeQualifierKinds.Value, "Guid.NewGuid", $"{CodeEdgeKinds.Calls} NewGuid"),
                ("Full", CodeQualifierKinds.Value, "DirectoryInfo.ResolveLinkTarget", $"{CodeEdgeKinds.Calls} ResolveLinkTarget"),
                ("Tested", CodeQualifierKinds.Value, "DirectoryInfo.ResolveLinkTarget", $"{CodeEdgeKinds.Calls} ResolveLinkTarget"),
                ("Opened", CodeQualifierKinds.Value, "Crate.Open", $"{CodeEdgeKinds.Calls} Open"),
                ("Listed", CodeQualifierKinds.Value, null, null),
                ("Typed", CodeQualifierKinds.Value, null, null),
                ("Nested", CodeQualifierKinds.Value, null, null),
            ],
            uses);
        Assert.Equal([("Also", "object"), ("Each", "object"), ("Kept", "Crate")], extract.Nodes.Where(node => node.Extends is not null).Select(node => (node.Name, node.Extends)));
        Assert.True(extract.InstancesByValue);
    }

    /// <summary>
    /// A variable of no type the file says is what its value is, as C# types it: one a pattern of no type declares - under a
    /// <c>not</c>, beside an <c>and</c>, in a switch's arm - is what the pattern tests, and the members a pattern beside it
    /// reads are that value's; a <c>var</c> given a member is a link to the use made for that member, read through its
    /// receiver as any chain is; one given another such variable is what that one is given; one given a variable of a said
    /// type is of that type. One given what the reader cannot type - what a delegate returns - stays a value of no said type.
    /// </summary>
    [Fact]
    public void AVariableOfNoSaidType_IsWhatItsValueIs_ThroughAPatternUnderANotAnAndOrASwitchsArm()
    {
        const string Text = """
            class Use
            {
                private Run _run;

                void Go(Crate crate, Func<Crate> pick)
                {
                    var support = _run.Graph!;
                    if (support.Tool is not { } tool) { return; }
                    tool.Lift();
                    if (crate is { } held and { Full: true }) { held.Open(); }
                    var again = support;
                    again.Close();
                    var same = crate;
                    same.Shut();
                    _ = crate switch { { } armed => armed.Weigh(), _ => 0 };
                    var picked = pick();
                    picked.Drop();
                }
            }
            """;
        string[] read = ["Lift", "Open", "Close", "Shut", "Weigh", "Drop", "Full"];

        var extract = Extractor.Extract(new CodeFileInput("Use.cs", Text));
        var made = extract.References.Where(reference => read.Contains(reference.Name, StringComparer.Ordinal))
            .Select(reference => (reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Kind == CodeQualifierKinds.Type ? extract.Written(reference.Qualifier) : null, reference.Qualifier?.Link is { } link ? $"{extract.References[link].Kind} {extract.References[link].Name}" : null))
            .ToList();

        Assert.Equal(
            [
                ("Lift", CodeQualifierKinds.Value, null, $"{CodeEdgeKinds.Uses} Tool"),
                ("Full", CodeQualifierKinds.Type, "Crate", null),
                ("Open", CodeQualifierKinds.Type, "Crate", null),
                ("Close", CodeQualifierKinds.Value, null, $"{CodeEdgeKinds.Uses} Graph"),
                ("Shut", CodeQualifierKinds.Type, "Crate", null),
                ("Weigh", CodeQualifierKinds.Type, "Crate", null),
                ("Drop", CodeQualifierKinds.Value, null, null),
            ],
            made);
    }

    /// <summary>
    /// An <c>out var</c> a <c>TryGetValue</c> gives is what its receiver holds - a .NET dictionary's or set's last type
    /// argument - where the variable, the parameter, the field or the property it is called on is declared of one, named
    /// alone or after <c>this.</c>, nullable or qualified alike; a local of the name hides the field, which <c>this.</c> still
    /// names. Given by a dictionary of a type parameter's values, by a collection of another name, by a member of another
    /// value, by another method of a dictionary, or by another call, it stays a value of no said type.
    /// </summary>
    [Fact]
    public void AnOutVariableATryGetValueGives_IsWhatItsReceiverHolds_WhereItIsADictionaryOrASetOfOne()
    {
        const string Text = """
            class Depot<TItem>
            {
                private readonly Dictionary<string, Crate> _crates = new();
                private readonly Dictionary<string, TItem> _items = new();
                private readonly Lookup<string, Sack> _lookup = new();
                private readonly Dictionary<string, Rake> _hidden = new();

                private System.Collections.Concurrent.ConcurrentDictionary<int, Barrow>? Barrows { get; }

                void Go(IReadOnlyDictionary<string, Shed> sheds, HashSet<Gate> gates, Gate probe, Yard yard)
                {
                    if (_crates.TryGetValue("a", out var crate)) { crate.Lift(); }
                    if (this.Barrows!.TryGetValue(1, out var barrow)) { barrow.Push(); }
                    if (sheds.TryGetValue("s", out var shed)) { shed.Paint(); }
                    if (gates.TryGetValue(probe, out var gate)) { gate.Swing(); }
                    var hoes = new Dictionary<int, Hoe>();
                    if (hoes.TryGetValue(1, out var hoe)) { hoe.Dig(); }
                    SortedDictionary<int, Spade> spades = new();
                    if (spades.TryGetValue(1, out var spade)) { spade.Turn(); }
                    var _hidden = new Dictionary<int, Fork>();
                    if (_hidden.TryGetValue(1, out var fork)) { fork.Pitch(); }
                    if (this._hidden.TryGetValue("r", out var rake)) { rake.Sweep(); }
                    if (_crates.TryTake("t", out var taken)) { taken.Load(); }
                    if (_items.TryGetValue("i", out var item)) { item.Weigh(); }
                    if (_lookup.TryGetValue("l", out var looked)) { looked.Tie(); }
                    if (yard.Sheds.TryGetValue("y", out var inner)) { inner.Lock(); }
                    Take(out var other);
                    other.Spin();
                }
            }
            """;
        string[] read = ["Lift", "Push", "Paint", "Swing", "Dig", "Turn", "Pitch", "Sweep", "Load", "Weigh", "Tie", "Lock", "Spin"];

        var extract = Extractor.Extract(new CodeFileInput("Depot.cs", Text));
        var made = extract.References.Where(reference => read.Contains(reference.Name, StringComparer.Ordinal))
            .Select(reference => (reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Kind == CodeQualifierKinds.Type ? extract.Written(reference.Qualifier) : null))
            .ToList();

        Assert.Equal(
            [
                ("Lift", CodeQualifierKinds.Type, "Crate"),
                ("Push", CodeQualifierKinds.Type, "Barrow"),
                ("Paint", CodeQualifierKinds.Type, "Shed"),
                ("Swing", CodeQualifierKinds.Type, "Gate"),
                ("Dig", CodeQualifierKinds.Type, "Hoe"),
                ("Turn", CodeQualifierKinds.Type, "Spade"),
                ("Pitch", CodeQualifierKinds.Type, "Fork"),
                ("Sweep", CodeQualifierKinds.Type, "Rake"),
                ("Load", CodeQualifierKinds.Value, null),
                ("Weigh", CodeQualifierKinds.Value, null),
                ("Tie", CodeQualifierKinds.Value, null),
                ("Lock", CodeQualifierKinds.Value, null),
                ("Spin", CodeQualifierKinds.Value, null),
            ],
            made);
    }

    /// <summary>
    /// A variable of no said type a loop or a query walks with - a <c>foreach</c>'s, an <c>await foreach</c>'s, a
    /// <c>from</c>'s, a <c>join</c>'s - is each item of what it walks, never that itself: an array's element, a list's, a
    /// set's or an enumerable's last type argument, where the variable, the parameter, the field or the property walked is
    /// declared of one, named alone or after <c>this.</c>, and a variable given such an item is of its type. A dictionary's
    /// item, a pair, says no type; one of a type parameter's items, or walked off a call or a member of another value, stays
    /// a value of no said type.
    /// </summary>
    [Fact]
    public void AVariableALoopOrAQueryWalksWith_IsEachItemOfWhatItWalks_WhereThatIsACollectionOfOne()
    {
        const string Text = """
            class Depot<TItem>
            {
                private readonly List<Crate> _crates = new();
                private IReadOnlyList<Barrow> Barrows { get; } = [];
                private readonly TItem[] _items = [];

                async Task Go(Shed[] sheds, HashSet<Gate> gates, IAsyncEnumerable<Hoe> hoes, Dictionary<int, Spade> spades, Yard yard)
                {
                    foreach (var crate in _crates) { crate.Lift(); }
                    foreach (var barrow in this.Barrows) { barrow.Push(); }
                    foreach (var shed in sheds) { shed.Paint(); var same = shed; same.Wipe(); }
                    foreach (var gate in gates!) { gate.Swing(); }
                    await foreach (var hoe in hoes) { hoe.Dig(); }
                    foreach (var spade in spades) { spade.Turn(); }
                    foreach (var item in _items) { item.Weigh(); }
                    foreach (var inner in yard.Sheds) { inner.Lock(); }
                    foreach (var made in Make()) { made.Spin(); }
                    var rakes = new List<Rake>();
                    var swept = from rake in rakes join box in _crates on rake.Id equals box.Id select rake.Sweep() + box.Load();
                }
            }
            """;
        string[] read = ["Lift", "Push", "Paint", "Wipe", "Swing", "Dig", "Turn", "Weigh", "Lock", "Spin", "Sweep", "Load"];

        var extract = Extractor.Extract(new CodeFileInput("Depot.cs", Text));
        var made = extract.References.Where(reference => read.Contains(reference.Name, StringComparer.Ordinal))
            .Select(reference => (reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Kind == CodeQualifierKinds.Type ? extract.Written(reference.Qualifier) : null))
            .ToList();

        Assert.Equal(
            [
                ("Lift", CodeQualifierKinds.Type, "Crate"),
                ("Push", CodeQualifierKinds.Type, "Barrow"),
                ("Paint", CodeQualifierKinds.Type, "Shed"),
                ("Wipe", CodeQualifierKinds.Type, "Shed"),
                ("Swing", CodeQualifierKinds.Type, "Gate"),
                ("Dig", CodeQualifierKinds.Type, "Hoe"),
                ("Turn", CodeQualifierKinds.Value, null),
                ("Weigh", CodeQualifierKinds.Value, null),
                ("Lock", CodeQualifierKinds.Value, null),
                ("Spin", CodeQualifierKinds.Value, null),
                ("Sweep", CodeQualifierKinds.Type, "Rake"),
                ("Load", CodeQualifierKinds.Type, "Crate"),
            ],
            made);
    }

    /// <summary>
    /// A variable is of the type its declaration says - a parameter's, a local's or a new one's given to a <c>var</c>, a
    /// loop's, a catch's, a pattern's, an <c>out</c> one's, a query's, a primary constructor's parameter - a local hides a
    /// field of its name, and one name declared with two types says neither.
    /// </summary>
    [Fact]
    public void AVariable_IsOfTheTypeItsDeclarationSays_AndALocalHidesAField()
    {
        const string Text = """
            class Yard(Gate gate)
            {
                private Shed shed;

                void Walk(IEnumerable<Crate> crates, object thing)
                {
                    gate.Open();
                    shed.Paint();
                    foreach (Crate each in crates) { each.Lift(); }
                    try { } catch (Fault fault) { fault.Log(); }
                    if (thing is Barrow barrow) { barrow.Push(); }
                    Take(out Rake rake);
                    rake.Sweep();
                    var lifted = from Crate lift in crates select lift.Weigh();
                    if (thing is Hoe twice) { twice.Dig(); }
                    if (thing is Spade twice) { twice.Dig(); }
                    var shed = new Barn();
                    shed.Paint();
                }
            }
            """;

        var calls = Extractor.Extract(new CodeFileInput("Yard.cs", Text)).References.Where(reference => reference.Kind == CodeEdgeKinds.Calls && reference.Qualifier is not null)
            .Select(reference => (reference.Name, reference.Qualifier!.Kind, reference.Qualifier.Name?.Whole())).ToList();

        Assert.Equal(
            [
                ("Open", CodeQualifierKinds.Type, "Gate"),
                ("Paint", CodeQualifierKinds.Type, "Barn"),
                ("Lift", CodeQualifierKinds.Type, "Crate"),
                ("Log", CodeQualifierKinds.Type, "Fault"),
                ("Push", CodeQualifierKinds.Type, "Barrow"),
                ("Sweep", CodeQualifierKinds.Type, "Rake"),
                ("Weigh", CodeQualifierKinds.Type, "Crate"),
                ("Dig", CodeQualifierKinds.Value, null),
                ("Dig", CodeQualifierKinds.Value, null),
                ("Paint", CodeQualifierKinds.Type, "Barn"),
            ],
            calls);
    }

    /// <summary>
    /// The types a declaration's signature, attributes and constraints name, and those a body names in a <c>new</c>, a
    /// <c>typeof</c>, a cast, an <c>as</c>, an <c>is</c>, a pattern or a local variable's declaration, are references, and
    /// a target-typed <c>new</c> makes the type it is given to - a generic one with its count of
    /// type arguments, an attribute with <c>Attribute</c> after its name; a type parameter, a built-in type, <c>var</c> and
    /// <c>dynamic</c> are none.
    /// </summary>
    [Fact]
    public void TheTypesADeclarationNames_AreReferences()
    {
        const string Text = """
            [Serializable, Tools.Marked]
            class Holder<T> : Base<Item>, IList<T> where T : IItem
            {
                [Obsolete] Map<Key, (Value, Other)>? Pick(T[] items, ref Ticket ticket, dynamic loose, var bad) => null;

                void Look(object thing)
                {
                    var a = typeof(Seen);
                    var b = (Cast)thing;
                    var c = thing as Soft;
                    var d = thing is Checked;
                    var e = thing is Patterned p;
                    var f = new Made<Inner>();
                    var g = new Nested.Deep();
                    Local local = default;
                    foreach (Each each in new Each[0]) { }
                    try { } catch (Caught caught) { }
                    Parse(out Outed outed);
                    Target target = new();
                }
            }
            """;

        var references = Extractor.Extract(new CodeFileInput("Holder.cs", Text)).References.Where(reference => reference.Kind != CodeEdgeKinds.Calls)
            .Select(reference => (reference.Kind, reference.Name, reference.Qualifier?.Name)).ToList();

        // A type a declaration names is a type qualifier's, never a value's.
        Assert.All(
            Extractor.Extract(new CodeFileInput("Holder.cs", Text)).References.Where(reference => reference.Kind != CodeEdgeKinds.Calls && reference.Qualifier is not null),
            reference => Assert.Equal(CodeQualifierKinds.Type, reference.Qualifier!.Kind));

        Assert.Equal(
            [
                (CodeEdgeKinds.References, "SerializableAttribute", null),
                (CodeEdgeKinds.References, "MarkedAttribute", "Tools"),
                (CodeEdgeKinds.Inherits, "Base`1", null),
                (CodeEdgeKinds.References, "Item", null),
                (CodeEdgeKinds.Implements, "IList`1", null),
                (CodeEdgeKinds.References, "IItem", null),
                (CodeEdgeKinds.References, "ObsoleteAttribute", null),
                (CodeEdgeKinds.References, "Ticket", null),
                (CodeEdgeKinds.References, "Map`2", null),
                (CodeEdgeKinds.References, "Key", null),
                (CodeEdgeKinds.References, "Value", null),
                (CodeEdgeKinds.References, "Other", null),
                (CodeEdgeKinds.References, "Seen", null),
                (CodeEdgeKinds.References, "Cast", null),
                (CodeEdgeKinds.References, "Soft", null),
                (CodeEdgeKinds.References, "Checked", null),
                (CodeEdgeKinds.References, "Patterned", null),
                (CodeEdgeKinds.Instantiates, "Made`1", null),
                (CodeEdgeKinds.References, "Inner", null),
                (CodeEdgeKinds.Instantiates, "Deep", "Nested"),
                (CodeEdgeKinds.References, "Local", null),
                (CodeEdgeKinds.References, "Each", null),
                (CodeEdgeKinds.References, "Each", null),
                (CodeEdgeKinds.References, "Caught", null),
                (CodeEdgeKinds.References, "Outed", null),
                (CodeEdgeKinds.References, "Target", null),
                (CodeEdgeKinds.Instantiates, "Target", null),
            ],
            references);
    }

    /// <summary>
    /// Of a file its compiler binds, a target-typed <c>new()</c> makes the type its compiler binds it to wherever it stands - an
    /// argument, a return, an assignment as well as a declaration - and through an alias: the value the code makes there.
    /// </summary>
    [Fact]
    public void ATargetTypedNew_MakesTheTypeItsCompilerBindsItTo_WhereverItStands()
    {
        const string Shelf = "src/App/Shelf.cs";
        var extract = AffectedTree.BoundExtracts((Shelf, """
            using Crate = Box;

            public sealed class Box { }

            public static class Shelf
            {
                public static Box? Held;

                public static void Use(Box box) { }

                public static void Fill() => Use(new());

                public static Box Give() => new();

                public static void Put() => Held = new();

                public static void Declared() { Crate crate = new(); }
            }

            """))[Shelf];

        Assert.Equal(
            ["csharp:/Tree/Shelf.Fill() Box", "csharp:/Tree/Shelf.Give() Box", "csharp:/Tree/Shelf.Put() Box", "csharp:/Tree/Shelf.Declared() Box"],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Instantiates).Select(reference => $"{reference.From.Whole()} {reference.Name}"));
    }

    /// <summary>
    /// A type code gives a member as a type argument, whatever the member is called on, is a reference, with each type
    /// argument of its own - those of every part of a name, left of a dot too - as is one an array, a <c>default</c>, a
    /// <c>stackalloc</c> or a <c>sizeof</c> is of, a lambda's, an anonymous method's or a local function's parameter, return,
    /// constraint or attribute names, or a query's range variable is cast to: each once, and of none a type parameter -
    /// a generic local function's own within it alone - or a built-in type. A change to any of them can break the code
    /// that names it, and with no reference the walk from it reaches no test.
    /// </summary>
    [Theory]
    [InlineData("ImmutableArray<Cart>.Builder builder = null;", "ImmutableArray`1.Builder Cart")]
    [InlineData("Dictionary<string, Cart>.ValueCollection values = null;", "Dictionary`2.ValueCollection Cart")]
    [InlineData("var made = new Outer<Cart>.Inner<Line>();", "Cart Line")]
    [InlineData("Func<Cart, int> count = (Cart cart) => 1;", "Func`2 Cart Cart")]
    [InlineData("Func<Cart, int> count = delegate (Cart cart) { return 1; };", "Func`2 Cart Cart")]
    [InlineData("var make = Cart ([Marked] Line line) => null;", "Cart Line MarkedAttribute")]
    [InlineData("Cart Count<TItem>(Line line, TItem item) where TItem : Tag => null;", "Cart Tag Line")]
    [InlineData("void Keep<TItem>() { TItem kept = default; Add<TItem>(); } TItem after = default;", "TItem")]
    [InlineData("var carts = from Cart cart in thing.All select cart;", "Cart")]
    [InlineData("var pairs = from Cart cart in thing.All join Line line in thing.Lines on cart.Id equals line.Id select cart;", "Cart Line")]
    [InlineData("Add<Cart>();", "Cart")]
    [InlineData("this.Add<Cart, List<Item>>();", "Cart List`1 Item")]
    [InlineData("Add<Shop.Cart?, (Item, Tag[])>()?.Go<Other>();", "Shop.Cart Item Tag Other")]
    [InlineData("thing?.Add<Cart>().Done<Other>();", "Cart Other")]
    [InlineData("Box<Cart>.Open();", "Cart")]
    [InlineData("var open = Box<Cart>.Opened;", "Cart")]
    [InlineData("Func<int> add = Add<Cart>;", "Func`1 Cart")]
    [InlineData("Add<T, int>();", "")]
    [InlineData("var box = new Box<Cart>();", "Cart")]
    [InlineData("var of = typeof(Box<Cart>);", "Box`1 Cart")]
    [InlineData("var carts = new Cart[2, 3];", "Cart")]
    [InlineData("var carts = new Box<Cart>[2][];", "Box`1 Cart")]
    [InlineData("var carts = new T[2];", "")]
    [InlineData("var cart = default(Cart);", "Cart")]
    [InlineData("var size = sizeof(Cart);", "Cart")]
    [InlineData("Span<Cart> carts = stackalloc Cart[2];", "Span`1 Cart Cart")]
    public void ATypeCodeGives_IsAReference(string code, string expected)
    {
        var extract = Extractor.Extract(new CodeFileInput("Gives.cs", $"class Gives {{ void Run<T>(Thing thing) {{ {code} }} }}\n"));

        Assert.Equal(
            $"Thing {expected}".TrimEnd(),
            string.Join(' ', extract.References.Where(reference => reference.Kind == CodeEdgeKinds.References).Select(reference => ExtractText.Qualify(reference.Qualifier?.Name, reference.Name).Whole())));
    }

    /// <summary>
    /// A generic method passed by its name alone - an argument, a value given to a variable - is a use of it, as such a
    /// name without type arguments is, so a change to it reaches the code that hands it on; a call of it is a call, the
    /// type a member access goes through no use, and a local function passed so is a use of its own node.
    /// </summary>
    [Fact]
    public void AGenericMethodPassedByItsNameAlone_IsAUseOfIt()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Pass.cs", """
            class Pass
            {
                void Run(Thing thing)
                {
                    thing.Select(Map<Cart>);
                    Func<int> add = Add<Cart>;
                    Map<Cart>();
                    Box<Cart>.Open();
                    thing.Go(Keep<Cart>);
                    int Keep<TItem>() => 0;
                }
            }
            """));

        const string Run = "csharp:Pass.Run(Thing)";

        Assert.Equal([(Run, "Map", 5, ""), (Run, "Add", 6, ""), (Run, "Keep", 9, $"own {Run}.<Keep>")], Uses(extract));
    }

    /// <summary>
    /// A base list is read by what declares it: an interface extends its bases, a struct implements each, and a class
    /// inherits its first unless it is named as an interface is - in a file no compiler binds, as this one
    /// (<see cref="ABoundBaseList_IsInheritedOrImplemented_ByWhatItsCompilerBindsEachTo"/>) - and implements the rest; an <c>override</c> names the
    /// member of a base it overrides. A positional record holds the <c>Deconstruct</c> the compiler makes of it, which reads
    /// each positional property.
    /// </summary>
    [Fact]
    public void ABaseList_IsInheritedOrImplemented_ByWhatDeclaresIt()
    {
        const string Text = """
            interface IOne : ITwo, Three { }
            struct Pair : IFirst, Second { }
            record struct Point : IThird;
            class Plain : IFace, Other { }
            class Derived : Parent, IFace
            {
                public override string ToString() => string.Empty;
                public override int Count { get; }
            }
            record Rec(int X) : Parent(X);
            """;

        var extract = Extractor.Extract(new CodeFileInput("Bases.cs", Text));

        Assert.Equal(
            [
                ("csharp:IOne", CodeEdgeKinds.Inherits, "ITwo"),
                ("csharp:IOne", CodeEdgeKinds.Inherits, "Three"),
                ("csharp:Pair", CodeEdgeKinds.Implements, "IFirst"),
                ("csharp:Pair", CodeEdgeKinds.Implements, "Second"),
                ("csharp:Point", CodeEdgeKinds.Implements, "IThird"),
                ("csharp:Plain", CodeEdgeKinds.Implements, "IFace"),
                ("csharp:Plain", CodeEdgeKinds.Implements, "Other"),
                ("csharp:Derived", CodeEdgeKinds.Inherits, "Parent"),
                ("csharp:Derived", CodeEdgeKinds.Implements, "IFace"),
                ("csharp:Derived", CodeEdgeKinds.Calls, "Parent"),
                ("csharp:Derived.ToString()", CodeEdgeKinds.Overrides, "ToString"),
                ("csharp:Derived.ToString()", CodeEdgeKinds.Uses, "Empty"),
                ("csharp:Derived.Count", CodeEdgeKinds.Overrides, "Count"),
                ("csharp:Rec", CodeEdgeKinds.Inherits, "Parent"),
                ("csharp:Rec", CodeEdgeKinds.Calls, "Parent"),
                ("csharp:Rec.Deconstruct(out int)", CodeEdgeKinds.Uses, "X"),
            ],
            extract.References.Select(reference => (reference.From.Whole(), reference.Kind, reference.Name)));

        Assert.Equal(("record", "record struct Point : IThird"), (extract.Nodes.Single(node => node.Id == "csharp:Point").SubKind, extract.Nodes.Single(node => node.Id == "csharp:Point").Signature));
        Assert.All(extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Overrides), reference => Assert.Equal(CodeQualifierKinds.Base, reference.Qualifier?.Kind));
    }

    /// <summary>
    /// Of a file its compiler binds, the first base a class or a record names is inherited where the compiler binds it to a
    /// class and implemented where to an interface, whatever its name says: an abstract class named as an interface is is
    /// inherited, an interface named as none is implemented. What a struct and an interface name, and
    /// a class names after its first, is read as in a file no compiler binds. Red with the kind read off the name
    /// (<c>CSharpExtractor.LooksLikeInterface</c>) in a bound file: then a class built on <c>ITopic</c> is no class built on
    /// it, and every reader of its <c>inherits</c> edge - the tests a base declares, a store of a constructor of a type
    /// built on the item's - misses it.
    /// </summary>
    [Fact]
    public void ABoundBaseList_IsInheritedOrImplemented_ByWhatItsCompilerBindsEachTo()
    {
        const string Bases = "src/App/Bases.cs";
        var extract = AffectedTree.BoundExtracts((Bases, """
            public abstract class ITopic { }

            public interface Face { }

            public interface IFace { }

            public class Built : ITopic, IFace { }

            public class Plain : Face { }

            public record Kept : Face;

            public struct Pair : Face, IFace { }

            public interface IOne : Face { }

            """))[Bases];

        Assert.Equal(
            [
                ("csharp:/Tree/Built", CodeEdgeKinds.Inherits, "ITopic"),
                ("csharp:/Tree/Built", CodeEdgeKinds.Implements, "IFace"),
                ("csharp:/Tree/Plain", CodeEdgeKinds.Implements, "Face"),
                ("csharp:/Tree/Kept", CodeEdgeKinds.Implements, "Face"),
                ("csharp:/Tree/Pair", CodeEdgeKinds.Implements, "Face"),
                ("csharp:/Tree/Pair", CodeEdgeKinds.Implements, "IFace"),
                ("csharp:/Tree/IOne", CodeEdgeKinds.Inherits, "Face"),
            ],
            extract.References.Where(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.Implements).Select(reference => (reference.From.Whole(), reference.Kind, reference.Name)));
    }

    /// <summary>
    /// A member's id is its type's qualified name, its own - an explicit interface implementation's with the interface - and
    /// its parameter types with <c>ref</c>, <c>out</c> and <c>in</c>; a generic one's with its count of type parameters;
    /// two alike in one file are told apart by their order.
    /// </summary>
    [Fact]
    public void AMembersId_IsItsTypes_ItsName_AndItsParameterTypes()
    {
        const string Text = """
            namespace N.M
            {
                class Outer<K, V>
                {
                    class Inner { }
                    void Take<T>(ref T one, out int two, in Dictionary<string, (int a, int b)> three) { two = 0; }
                    void IDisposable.Dispose() { }
                    void Same() { }
                    void Same() { }
                    int IList<int>.this[int at] => at;
                }
            }
            """;

        Assert.Equal(
            [
                "csharp:N.M",
                "csharp:N.M.Outer`2",
                "csharp:N.M.Outer`2.Inner",
                "csharp:N.M.Outer`2.Take`1(ref T,out int,in Dictionary<string,(int,int)>)",
                "csharp:N.M.Outer`2.IDisposable.Dispose()",
                "csharp:N.M.Outer`2.Same()",
                "csharp:N.M.Outer`2.Same()~2",
                "csharp:N.M.Outer`2.IList`1.this[int]",
            ],
            Extractor.Extract(new CodeFileInput("Outer.cs", Text)).Nodes.Select(node => node.Id.Whole()));
    }

    /// <summary>
    /// What a call cannot be bound to is marked dynamic with its line, and linked to nothing: a call on a <c>dynamic</c>
    /// value and a delegate's invocation, which are handed what they call. What reflection finds or makes is read only where
    /// the compiler binds the file (<see cref="CSharpFindersTests"/>): a reading of its syntax alone marks none of it.
    /// </summary>
    [Fact]
    public void WhatACallCannotBeBoundTo_IsMarkedDynamic()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/App/Program.cs", Program));

        Assert.Equal(
            [
                (6, "a call on 'loose', which is dynamic"),
                (8, "a delegate invoked through 'twice'"),
            ],
            extract.Dynamic.Select(mark => (mark.Line, mark.Why)));
        Assert.Equal([CSharpExtractor.DynamicCall, CSharpExtractor.DynamicCall], extract.Dynamic.Select(mark => mark.Kind));
        CodeGraphContract.Signed(Extractor, extract, "src/App/Program.cs");
        Assert.DoesNotContain(extract.References, reference => reference.Name is "Spin" or "twice");
        Assert.Equal(CodeQualifierKinds.Own, extract.References.Single(reference => reference.Name == "Report").Qualifier?.Kind);

        const string Text = """
            class C
            {
                event Action Changed;
                dynamic _loose;
                void Run(Func<int> make, Handler handle, dynamic loose, object thing, Type type)
                {
                    make.Invoke();
                    handle(1);
                    Changed?.Invoke();
                    typeof(C).GetMethod(nameof(Run));
                    Activator.CreateInstance<C>();
                    loose();
                    loose.Inner.Go();
                    ((dynamic)thing).Go();
                    this._loose.Go();
                    System.Activator.CreateInstance(type);
                    type.GetProperty("Name");
                    type.InvokeMember("Run", default, null, null, null);
                }
            }
            delegate void Handler(int at);
            """;

        var marked = Extractor.Extract(new CodeFileInput("C.cs", Text));

        Assert.Equal(
            [
                (7, "a delegate invoked through 'make'"),
                (8, "a delegate invoked through 'handle'"),
                (9, "a delegate invoked through 'Changed'"),
                (12, "a call on 'loose', which is dynamic"),
                (13, "a call on 'loose', which is dynamic"),
                (14, "a call on '(dynamic)', which is dynamic"),
                (15, "a call on '_loose', which is dynamic"),
            ],
            marked.Dynamic.Select(mark => (mark.Line, mark.Why)));
        Assert.Equal(Enumerable.Repeat(CSharpExtractor.DynamicCall, 7), marked.Dynamic.Select(mark => mark.Kind));
        Assert.DoesNotContain(marked.Dynamic, mark => mark.Unread);
        CodeGraphContract.Signed(Extractor, marked, "C.cs");
        Assert.DoesNotContain(marked.References, reference => reference.Name is "Go" or "Invoke" or "loose" or "handle");

        // A dynamic value says no type its calls are found through.
        Assert.Null(marked.Nodes.Single(node => node.Name == "_loose").ValueType);
    }

    /// <summary>A file is generated where its name ends as a generator's do, or its first comment says <c>&lt;auto-generated&gt;</c>.</summary>
    [Theory]
    [InlineData("src/Resources.Designer.cs", "class R { }", "its name ends with .Designer.cs, as a generator's files are")]
    [InlineData("src/Api.GENERATED.CS", "class R { }", "its name ends with .GENERATED.CS, as a generator's files are")]
    [InlineData("obj/TemporaryGeneratedFile_0a1b.cs", "class R { }", "its name begins with TemporaryGeneratedFile_, as a build's passing files are")]
    [InlineData("src/Old.cs", "// <autogenerated />\nclass R { }", "it begins with a comment marking it <auto-generated>")]
    [InlineData("src/Block.cs", "/* <auto-generated/> */ class R { }", "it begins with a comment marking it <auto-generated>")]
    [InlineData("obj/Api.g.cs", "class R { }", "its name ends with .g.cs, as a generator's files are")]
    [InlineData("obj/View.g.i.cs", "class R { }", "its name ends with .g.i.cs, as a generator's files are")]
    [InlineData("src/Made.cs", "// <auto-generated>\n//   By a tool.\n// </auto-generated>\nclass R { }", "it begins with a comment marking it <auto-generated>")]
    [InlineData("src/Hand.cs", "// written by hand\nclass R { } // <auto-generated>", null)]
    public void AFile_IsGenerated_ByItsNameOrItsMarker(string path, string text, string? why)
        => Assert.Equal(why, Extractor.Extract(new CodeFileInput(path, text)).Generated);

    /// <summary>
    /// Lines are the core's: a line separator, a paragraph separator, a next-line character and a form feed - which the
    /// parser's own lines break at too, but an editor and git do not - leave a node on the line the core counts.
    /// </summary>
    [Fact]
    public void Lines_AreCountedAsTheCoreCountsThem()
    {
        var extract = Extractor.Extract(new CodeFileInput("A.cs", "class A\r{\n    string s = @\"one\u2028two\u2029three\u0085four\f\";\n    void M() { }\r\n}\n"));

        Assert.Equal([("csharp:A", 1, 5), ("csharp:A.s", 3, 3), ("csharp:A.M()", 4, 4)], extract.Nodes.Select(node => (node.Id.Whole(), node.Start, node.End)));
    }

    /// <summary>
    /// The names code under a preprocessor branch the parse does not take writes are kept, those of what a string holds and of a branch within it among them, and no word of the language, and of the parts of one file, those of each.
    /// </summary>
    [Fact]
    public void CodeUnderABranchNotTaken_IsToldByTheNamesItWrites()
    {
        var extract = Extractor.Extract(new CodeFileInput("A.cs", """
            class A
            {
            #if DEBUG
                /// <summary>Said.</summary>
                void Hidden(Shop shop) { shop.Open("Text", $"held {shop.Name:N0} {(shop.Closed ? $"{Deep}" : "")}"); } // Comment
            #if TRACE
                partial int Second(@value held) => value.Third(nameof(Shop));
            #endif
            #else
                void Shown() { Seen(); }
            #endif
            }
            """));

        Assert.Equal(["Closed", "Deep", "Hidden", "Name", "Open", "Second", "Shop", "Third", "held", "shop", "value"], extract.LeftOut);
        CodeGraphContract.Signed(Extractor, extract, "A.cs");

        // Of the parts of one file, those of each.
        FileExtract Of(params string[] names) => new([]) { LeftOut = names.Length == 0 ? null : names };
        Assert.Equal(["Close", "Open"], EmbeddedCode.Merged(Of("Open"), [Of("Close", "Open"), Of()]).LeftOut);
    }

    /// <summary>
    /// Of a file two builds compile, each of which takes another branch, a name is left out only where a place that writes it is taken by neither, however many branches write it and wherever each reading's
    /// left-out code begins; one that a build reads whole leaves out nothing.
    /// </summary>
    [Fact]
    public void ANameOfABranchAnyBuildTakes_IsNotLeftOut()
    {
        const string Text = """
            class A
            {
                void M(Shop shop)
                {
            #if FIRST
                    shop.Open(1);
            #if NEVER
                    shop.Lost();
            #endif
            #else
                    shop.Open(2);
            #if NEVER
                    shop.Gone();
            #endif
            #endif
            #if THIRD
                    shop.Third();
            #endif
                }
            }
            """;

        FileExtract Read(params string[] defines) => Extractor.Extract(new CodeFileInput("A.cs", string.Concat(defines.Select(define => $"#define {define}\n")) + new string('\n', 3 - defines.Length) + Text));

        Assert.Equal(["Gone", "Open", "Third", "shop"], Read("FIRST").LeftOut!.Where(name => name != "Lost"));
        Assert.Equal(["Gone", "Lost", "Third", "shop"], Read("FIRST").Joined(Read("OTHER")).LeftOut);
        Assert.Equal(["Gone", "Lost", "shop"], Read("FIRST").Joined(Read("OTHER")).Joined(Read("OTHER", "THIRD")).LeftOut);
        Assert.Null(Read("FIRST", "THIRD", "NEVER").Joined(Read("NEVER", "THIRD")).LeftOut);
    }

    /// <summary>A name in square brackets may be an attribute's, which is written without its ending; and what a string's holes hold is read however deep it nests, in parentheses and in strings within one another.</summary>
    [Fact]
    public void AnAttributeAndADeepString_OfABranchNotTaken_AreToldByTheirNames()
    {
        const int Deep = 20_000;
        var extract = Extractor.Extract(new CodeFileInput("A.cs", $"#if NEVER\n[Old(\"no\"), Other.Kept, WholeAttribute] class B {{ string s = $\"{{{new string('(', Deep)}Deep{new string(')', Deep)}}}\"; }}\n#endif\nclass A {{ }}\n"));

        Assert.Equal(["B", "Deep", "Kept", "KeptAttribute", "Old", "OldAttribute", "Other", "OtherAttribute", "WholeAttribute", "s"], extract.LeftOut);
        Assert.Equal("code under a preprocessor branch the parse does not take", Assert.Single(extract.Dynamic).Why);

        var within = string.Concat(Enumerable.Repeat("$\"{", Deep)) + "Within" + string.Concat(Enumerable.Repeat("}\"", Deep));
        Assert.Equal(["Within"], Extractor.Extract(new CodeFileInput("A.cs", $"#if NEVER\n{within}\n#endif\nclass A {{ }}\n")).LeftOut);
    }

    /// <summary>Of every form of a string the names its holes hold are told, each at its own line, and no word of its text, its escapes or a hole's format.</summary>
    [Fact]
    public void AStringOfABranchNotTaken_IsToldByWhatItsHolesHold()
    {
        const string Text = """"
            #if NEVER
            var a = $"text {{escaped}} {One:format} \"quoted\" {Two,Width:N0}{{{Three}}}";
            var b = $@"text ""quoted"" \{Four}
              more {Five
                .Six:yyyy
            MM}" + @$"{(Seven ? "plain {no}" : 'c')}";
            var c = $$"""
              { text } {{Eight}} {{{Nine:x}}} "text" #text
              {{$"{Ten}{{no}}"}}
              # {{Heading}} no
              """;
            var d = """raw {no}"""; var e = "plain {no}"; // {no} $"{no}"
            var f = $"left open {Eleven:x
            Twelve();
            #endif
            class A { }
            """";

        Assert.Equal(["Eight", "Eleven", "Five", "Four", "Heading", "Nine", "One", "Seven", "Six", "Ten", "Three", "Twelve", "Two", "Width", "a", "b", "c", "d", "e", "f"], Extractor.Extract(new CodeFileInput("A.cs", Text)).LeftOut);
    }

    /// <summary>
    /// Code under a preprocessor branch the parse does not take is not seen - no symbol is defined - and is marked where
    /// it begins, as code that is no part of the extract.
    /// </summary>
    [Fact]
    public void CodeUnderABranchNotTaken_IsNotSeen_AndIsMarkedWhereItBegins()
    {
        const string Text = """
            class A
            {
            #if DEBUG
                void Hidden() { }
            #else
                void Shown() { }
            #endif
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("A.cs", Text));

        Assert.Equal(["csharp:A", "csharp:A.Shown()"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal([new ExtractDynamic(4, "code under a preprocessor branch the parse does not take", CSharpExtractor.LeftOutBranch) { Unread = true }], extract.Dynamic);
        CodeGraphContract.Signed(Extractor, extract, "A.cs");
    }

    /// <summary>
    /// An extension block's members are its static class's, each naming the block's receiver; an instance method's static
    /// form takes the receiver first, one argument more.
    /// </summary>
    [Fact]
    public void AnExtensionBlocksMembers_AreItsClasss_CalledOnItsReceiver()
    {
        const string Text = """
            static class Ext
            {
                extension(Item item)
                {
                    public int Weigh(int scale) => scale;
                    public static int Count() => 0;
                    public bool Heavy => true;
                }

                extension<T>(List<T> items)
                {
                    public T Weigh(int scale) { items.Clear(); return default; }
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("Ext.cs", Text));

        // Each member's id holds its block's receiver, so two blocks' members of one name are two whatever their order.
        Assert.Equal(
            [
                ("csharp:Ext", null, null, null),
                ("csharp:Ext.extension(Item).Weigh(int)", 1, 2, "Item"),
                ("csharp:Ext.extension(Item).Count()", 0, 0, null),
                ("csharp:Ext.extension(Item).Heavy", null, null, "Item"),
                ("csharp:Ext.extension(List<T>).Weigh(int)", 1, 2, "List`1"),
            ],
            extract.Nodes.Select(node => (node.Id.Whole(), node.MinArity, node.MaxArity, node.Extends)));
        Assert.Equal(
            ["csharp:Ext.extension(Item).Weigh(int)", "csharp:Ext.extension(Item).Count()", "csharp:Ext.extension(Item).Heavy"],
            extract.References.Where(reference => reference.Name == "Item").Select(reference => reference.From.Whole()));

        // The block's type parameter is no type, and its receiver is read by its name as a field is.
        Assert.DoesNotContain(extract.References, reference => reference.Name == "T");
        Assert.Contains(extract.References, reference => reference is { Name: "Clear", Qualifier: { Kind: CodeQualifierKinds.Type } } && reference.Qualifier!.Name!.Is("List`1"));
    }

    /// <summary>
    /// A record's positional parameters are its properties, each over its own lines with the record's documentation of
    /// it, but for one its body declares itself - an interface's implemented explicitly is none; a file-local type's id,
    /// and those of what it declares, hold its file's path, and its scope is closed.
    /// </summary>
    [Fact]
    public void ARecordsParameters_AreItsProperties_AndAFileLocalType_IsItsFilesAlone()
    {
        const string Text = """
            namespace App;

            /// <summary>A pair.</summary>
            /// <param name="Left">The left one. Read first.</param>
            record Pair(int Left, string Right, Item Items) : IPair
            {
                public string Right { get; } = Right;
                IList IPair.Items => null;
            }

            file static class Helpers
            {
                public static void Run() { }

                class Inner { }
            }

            file delegate void Done();

            class Holder : IHold
            {
                Crate IHold.Box => null;
                Item Box { get; }
                void Go() => Box.Open();
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("src/Gen.cs", Text));
        var left = extract.Nodes.Single(node => node.Id == "csharp:App.Pair.Left");

        Assert.Equal(("property", 5, 5, "int Left", "The left one.", "int", "csharp:App.Pair", "App.Pair"), (left.SubKind, left.Start, left.End, left.Signature, left.Summary, left.ValueType, left.Parent, left.Scope));
        Assert.Equal(7, Assert.Single(extract.Nodes, node => node.Name == "Right").Start);

        // An interface's member implemented explicitly hides no positional property, nor the type of a member of its name.
        Assert.Equal(["csharp:App.Pair.Items", "csharp:App.Pair.IPair.Items"], extract.Nodes.Where(node => node.Name == "Items").Select(node => node.Id.Whole()));
        Assert.Contains(extract.References, reference => reference is { Name: "Open", Qualifier: { Kind: CodeQualifierKinds.Type } } && reference.Qualifier!.Name!.Is("Item"));
        Assert.Equal(
            ["csharp:src/Gen.cs:App.Helpers", "csharp:src/Gen.cs:App.Helpers.Run()", "csharp:src/Gen.cs:App.Helpers.Inner", "csharp:src/Gen.cs:App.Done"],
            extract.Nodes.Where(node => node.Qualified.Whole().StartsWith("App.Helpers", StringComparison.Ordinal) || node.Name == "Done").Select(node => node.Id.Whole()));
        Assert.Equal(
            [("App", true), ("App.Pair", true), ("App.Helpers", false), ("App.Helpers.Inner", false), ("App.Done", false), ("App.Holder", true)],
            extract.Scopes.Select(scope => (scope.Name.Whole(), scope.Open)));
    }

    /// <summary>
    /// A receiver written with <c>!</c> or in parentheses is the value it wraps; an operator names the type it returns; a
    /// generic local function's call is its member's own.
    /// </summary>
    [Fact]
    public void ASuppressedOrParenthesizedReceiver_IsItsValue_AnOperatorNamesItsReturn_AndALocalGenericIsNoCall()
    {
        const string Text = """
            class Vec
            {
                Crate? crate;

                public static Pt operator +(Vec a, Vec b) => default;

                void Go()
                {
                    crate!.Open();
                    (crate!).Close();
                    Pick<int>(1);
                    void Pick<T>(T value) { }
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("Vec.cs", Text));

        Assert.Contains(extract.References, reference => reference is { Name: "Open", Qualifier: { Kind: CodeQualifierKinds.Type } } && reference.Qualifier!.Name!.Is("Crate"));
        Assert.Contains(extract.References, reference => reference is { Name: "Close", Qualifier: { Kind: CodeQualifierKinds.Type } } && reference.Qualifier!.Name!.Is("Crate"));
        Assert.Contains(extract.References, reference => reference is { Kind: CodeEdgeKinds.References, Name: "Pt" } && reference.From.Is("csharp:Vec.operator +(Vec,Vec)"));
        Assert.DoesNotContain(extract.References, reference => reference.Name == "Pick");
    }

    /// <summary>A test framework's attribute marks a test, written alone or qualified, with <c>Attribute</c> after it or not; another attribute does not.</summary>
    [Theory]
    [InlineData("[Fact]", true)]
    [InlineData("[Xunit.FactAttribute]", true)]
    [InlineData("[Theory, InlineData(1)]", true)]
    [InlineData("[NUnit.Framework.Test]", true)]
    [InlineData("[TestCase(1)]", true)]
    [InlineData("[TestCaseSource(nameof(Cases))]", true)]
    [InlineData("[TestMethod]", true)]
    [InlineData("[DataTestMethod]", true)]
    [InlineData("[TestMethodAttribute]", true)]
    [InlineData("[Benchmark]", false)]
    [InlineData("[Obsolete]", false)]
    public void ATestFrameworksAttribute_MarksATest(string attributes, bool test)
        => Assert.Equal(test, Extractor.Extract(new CodeFileInput("T.cs", $"class T {{ {attributes} void Run(int at) {{ }} }}")).Nodes.Single(node => node.Id == "csharp:T.Run(int)").Test);

    /// <summary>
    /// The file's string literals are kept by their value and their line - a constant's, a plain string's, an interpolated
    /// string's constant parts, its holes read as code - each that holds a character, however short.
    /// </summary>
    [Fact]
    public void TheFilesStringLiterals_AreKeptByValueAndLine()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Reads.cs", Reads));

        Assert.Equal(
            [
                (12, "hello world"),
                (27, " padding "),
                (27, "a "),
                (27, " part"),
            ],
            LiteralRow.Of(extract).Select(literal => (literal.Line, literal.Value)));
        Assert.Null(extract.Problem("csharp", CodeFileText.Lines(Reads).Count));
    }

    /// <summary>
    /// Every string the file holds is kept with the node whose code holds it, wherever it is written: a type's, a field's -
    /// its declaration's first variable's - an enum member's and a record's positional parameter's attributes, a delegate's
    /// parameter's, the file's own member for an assembly's attribute; a raw string over lines from the line after its quotes, a
    /// UTF-8 one by its text, an interpolated string's constant parts each one of its own; and an enum member's value
    /// reads what it names.
    /// </summary>
    [Fact]
    public void EveryStringIsKeptWithItsNode_AttributesAndAnEnumMembersValueAmongThem()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Orders.cs", """"
            [assembly: InternalsVisibleTo("Friends.Tests")]

            namespace App;

            [Route("api/orders")]
            public class Orders
            {
                [JsonPropertyName("user_id")] public int UserId, OtherId;

                public string Show(int id)
                {
                    var raw = """
                        raw "text"
                        """;
                    _ = "utf8 bytes"u8; return $"order {id} of {UserId}";
                }
            }

            public enum Flags { Read = 1, Write = 2, [EnumMember(Value = "all_flags")] All = Read | Write }

            public record Point([property: JsonPropertyName("x_pos")] int X, int Y = Defaults.Y);

            public delegate void Handler([Named("handler_arg")] int value);
            """"));

        Assert.Equal(
            [
                new LiteralRow("Friends.Tests", 1, "csharp:src/Orders.cs:[assembly]"),
                new LiteralRow("api/orders", 5, "csharp:App.Orders"),
                new LiteralRow("user_id", 8, "csharp:App.Orders.UserId"),
                new LiteralRow("raw \"text\"", 13, "csharp:App.Orders.Show(int)"),
                new LiteralRow("utf8 bytes", 15, "csharp:App.Orders.Show(int)"),
                new LiteralRow("order ", 15, "csharp:App.Orders.Show(int)"),
                new LiteralRow(" of ", 15, "csharp:App.Orders.Show(int)"),
                new LiteralRow("all_flags", 19, "csharp:App.Flags.All"),
                new LiteralRow("x_pos", 21, "csharp:App.Point.X"),
                new LiteralRow("handler_arg", 23, "csharp:App.Handler"),
            ],
            LiteralRow.Of(extract));
        Assert.Equal(
            [
                ("csharp:App.Orders.Show(int)", "UserId", 15, ""), ("csharp:App.Flags.All", "Value", 19, "type EnumMemberAttribute"), ("csharp:App.Flags.All", "Read", 19, ""),
                ("csharp:App.Flags.All", "Write", 19, ""), ("csharp:App.Point.Y", "Y", 21, "named Defaults"),
                ("csharp:App.Point.Deconstruct(out int,out int)", "X", 21, ""), ("csharp:App.Point.Deconstruct(out int,out int)", "Y", 21, ""),
            ],
            Uses(extract));
    }

    /// <summary>
    /// A use is of a value the code reads: a named argument's value and not its name, an initializer's and a <c>with</c>'s
    /// members and a property pattern's as their type's, no anonymous type's name, no discard and no primary constructor's
    /// parameter; <c>this.x</c> is the type's own; a receiver's first name is read where it is a field, a value of no
    /// capital, or a name with one in a type that has a base, which may declare a member of that name; and a chain is read
    /// whole, each name's use made before the next's and qualified by the names before it.
    /// </summary>
    [Fact]
    public void AUseIsOfAValueTheCodeReads_QualifiedAsWhatHoldsIt()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Invoice.cs", """
            namespace App;

            public class Invoice(int seed) : Base(seed)
            {
                public int Total { get; set; }
                private readonly List<string> _items = new();
                private int count;

                public Invoice Make(Board board)
                {
                    Configure(timeout: DefaultTimeout);
                    var order = new Order { Total = 5 };
                    var copy = order with { Total = 6 };
                    var anon = new { Id = seed };
                    _ = _items.Count;
                    this.count = Math.Max(1, 2);
                    if (board is { Name: "x" }) { }
                    return a.b.c.d.e.f.g.h.i.j;
                }
            }
            """));

        const string Make = "csharp:App.Invoice.Make(Board)";

        Assert.Equal(
            [
                (Make, "DefaultTimeout", 11, ""), (Make, "Total", 12, "type Order"), (Make, "Total", 13, "type Order"), (Make, "Count", 15, "type List`1"), (Make, "_items", 15, ""),
                (Make, "count", 16, "this"), (Make, "Math", 16, ""), (Make, "Name", 17, "type Board"), (Make, "b", 18, "value a"), (Make, "c", 18, "value a.b"), (Make, "d", 18, "value a.b.c"),
                (Make, "e", 18, "value a.b.c.d"), (Make, "f", 18, "value a.b.c.d.e"), (Make, "g", 18, "value a.b.c.d.e.f"), (Make, "h", 18, "value a.b.c.d.e.f.g"),
                (Make, "i", 18, "value a.b.c.d.e.f.g.h"), (Make, "j", 18, "value a.b.c.d.e.f.g.h.i"), (Make, "a", 18, ""),
            ],
            Uses(extract));
    }

    /// <summary>
    /// An extract keeps every string a file holds, however many and however short, in the order the file holds them, and
    /// the extract is one the core takes.
    /// </summary>
    [Fact]
    public void AnExtractKeepsEveryLiteral_HoweverManyTheFileHolds()
    {
        var strings = string.Join(", ", Enumerable.Range(0, 20_000).Select(index => $"\"v{index:D5}\""));
        var text = $"class Many {{ string[] All = [{strings}, \"ab\"]; }}";
        var extract = Extractor.Extract(new CodeFileInput("src/Many.cs", text));

        Assert.Equal([.. Enumerable.Range(0, 20_000).Select(index => $"v{index:D5}"), "ab"], LiteralRow.Of(extract).Select(literal => literal.Value));
        Assert.Null(extract.Problem("csharp", CodeFileText.Lines(text).Count));
    }

    /// <summary>
    /// A property pattern's path is read from the tested type - its first member, a capital beginning it, the type's - and
    /// a <c>base</c> read is the base type's; a path, and a chain from a <c>dynamic</c> root, is read whole however many
    /// names it holds: its first name a member of the tested type, and a call on it marked dynamic.
    /// </summary>
    [Fact]
    public void APatternsPathAndADynamicRoot_AreReadWholeHoweverLong()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Probe.cs", """
            namespace App;

            public class Probe : Base
            {
                public int Run(Board board, dynamic d)
                {
                    d.a.b.c.d.e.f.g.Go();
                    d.a.b.c.d.e.f.g.h.Go();
                    if (board is { Owner.Name: "x" }) { }
                    if (board is { a.b.c.d.e.f.g.h: 1 }) { }
                    if (board is { a.b.c.d.e.f.g.h.i: 1 }) { }
                    return base.Count;
                }
            }
            """));

        Assert.Equal([7, 8], extract.Dynamic.Select(dynamic => dynamic.Line));
        Assert.DoesNotContain(extract.References, reference => reference.Kind == CodeEdgeKinds.Calls && !reference.Implied);
        Assert.Equal(
            [("Name", 9, "value"), ("Owner", 9, "type Board"), ("a", 10, "type Board"), ("a", 11, "type Board"), ("Count", 12, "base")],
            Uses(extract).Where(use => use.Line >= 9 && use.Name is "Owner" or "Name" or "a" or "Count").Select(use => (use.Name, use.Line, use.Qualifier)));
    }

    /// <summary>
    /// A chain of sixty names after its first is a use of each and a call, each name's made before the next's: the use of
    /// the name after the first qualified by the first by its name, and the sixty after it - the call's last - each a link
    /// to the use of the name before it, so each writes every name before its own and none writes them again.
    /// </summary>
    [Fact]
    public void AChainOfSixtyNames_IsSixtyLinks_EachToTheUseOfTheNameBeforeIt()
    {
        var names = Enumerable.Range(0, 61).Select(index => $"n{index}").ToList();
        var extract = Extractor.Extract(new CodeFileInput("src/Long.cs", $"class Long {{ void Run() {{ {string.Join('.', names)}.Go(); }} }}"));
        var references = extract.References;

        // The first name's own use comes last, once the chain it begins is read.
        Assert.Equal([.. names.Skip(1), "Go", "n0"], references.Select(reference => reference.Name));
        Assert.Equal([.. Enumerable.Range(1, 61).Select(count => string.Join('.', names.Take(count))), null], references.Select(reference => extract.Written(reference.Qualifier)));
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Value, "n0"), references[0].Qualifier);
        Assert.Equal(
            Enumerable.Range(0, 60).Select(link => new ExtractQualifier(CodeQualifierKinds.Value) { Link = link }),
            references.Skip(1).Take(60).Select(reference => reference.Qualifier));
        Assert.Null(extract.Problem("csharp", 1));
    }

    /// <summary>
    /// A chain of a hundred thousand names is read on a loop of the reader's own, in a child given a small stack: a chain
    /// read by recursion would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task AChainOfAHundredThousandNames_IsReadWhole()
        => Assert.Equal(new ChildRunAnswer(0, "100001 n1.n2.n3", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(HundredThousandNames), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AChainOfAHundredThousandNames_IsReadWhole"/>: how many uses and calls its chain is - a use of each name and the call - and what the fourth name's use is qualified by.</summary>
    internal static string HundredThousandNames() => SmallStack.Run(() =>
    {
        var text = $"class Long {{ void Run() {{ {string.Join('.', Enumerable.Range(1, 100_000).Select(index => $"n{index}"))}.Go(); }} }}";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Long.cs", text));
        var fourth = extract.References.Single(reference => reference.Name == "n4");

        return string.Create(CultureInfo.InvariantCulture, $"{extract.References.Count(reference => reference.Kind is CodeEdgeKinds.Uses or CodeEdgeKinds.Calls)} {extract.Written(fourth.Qualifier)}");
    });

    private static IEnumerable<(string From, string Name, int Line, string Qualifier)> Uses(FileExtract extract)
        => extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Uses).Select(reference => (reference.From.Whole(), reference.Name, reference.Line, $"{reference.Qualifier?.Kind} {extract.Written(reference.Qualifier)}".Trim()));

    /// <summary>
    /// A use of a name the repository declares nowhere is left with no edge and no count: a use is recall, never a doubt.
    /// </summary>
    [Fact]
    public void AUseOfANameNowhereDeclared_HoldsNoEdge_AndDoubtsNothing()
    {
        var extract = Extractor.Extract(new CodeFileInput("src/Reads.cs", Reads));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("src/Reads.cs", "csharp", extract)], TreeRoots.Any);

        // text.Length names a member the file does not declare: no edge, and no external count.
        Assert.DoesNotContain(linked.Edges, edge => edge.To.EndsWith(".Length", StringComparison.Ordinal));
        Assert.Equal(0, linked.External.GetValueOrDefault("csharp:Reads.Reader.Take()"));
    }

    /// <summary>
    /// Two parts of one partial type, or two blocks of one namespace, in one file are one node over the lines from the
    /// first to the last, its summary the first said, holding what each part declares - nested types among it; a type of
    /// the name in another place is another.
    /// </summary>
    [Fact]
    public void PartsOfOneTypeOrNamespace_InOneFile_AreOneNode()
    {
        const string Text = """
            namespace A
            {
                partial class X
                {
                    void One() { }
                }
            }

            namespace B
            {
                partial class X { }
            }

            namespace A
            {
                /// <summary>Said here.</summary>
                partial class X
                {
                    void Two() { }

                    class Inner { }
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("X.cs", Text));
        var nodes = extract.Nodes.ToDictionary(node => node.Id);

        Assert.Equal(["csharp:A", "csharp:A.X", "csharp:A.X.One()", "csharp:B", "csharp:B.X", "csharp:A.X.Two()", "csharp:A.X.Inner"], extract.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal((1, 23, 2), (nodes["csharp:A"].Start, nodes["csharp:A"].End, nodes["csharp:A"].BodyStart));
        Assert.Equal((3, 22, "Said here."), (nodes["csharp:A.X"].Start, nodes["csharp:A.X"].End, nodes["csharp:A.X"].Summary));
        Assert.Equal(["csharp:A.X", "csharp:A.X"], new[] { "csharp:A.X.Two()", "csharp:A.X.Inner" }.Select(id => nodes[id].Parent));
        Assert.Null(extract.WithDigests(Text).Problem("csharp", new CodeFileInput("X.cs", Text).Lines.Count));
    }

    /// <summary>
    /// A label a goto names is no use, a goto case's constant one; a qualified name an is tests - x is State.Done - is a
    /// reference to the type it may name and a use of the constant it may be, as each an or pattern tests is.
    /// </summary>
    [Fact]
    public void ALabelAGotoNames_IsNoUse_AndAQualifiedNameAnIsTestsAUseToo()
    {
        const string Text = """
            namespace N;
            enum State { Done, Failed }
            class M
            {
                const int Two = 2;

                bool F(State s, int x)
                {
                    switch (x) { case 1: goto case Two; case 2: goto done; }
                    done:
                    if (s is State.Done) return true;
                    if (s is N.State.Failed) return false;
                    return s is State.Done or State.Failed;
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("M.cs", Text));

        Assert.Equal(
            [
                (CodeEdgeKinds.References, "State", 7, ""), (CodeEdgeKinds.Uses, "Two", 9, ""), (CodeEdgeKinds.References, "Done", 11, "type State"), (CodeEdgeKinds.Uses, "Done", 11, "named State"),
                (CodeEdgeKinds.References, "Failed", 12, "type N.State"), (CodeEdgeKinds.Uses, "Failed", 12, "named N.State"),
                (CodeEdgeKinds.Uses, "Done", 13, "named State"), (CodeEdgeKinds.Uses, "Failed", 13, "named State"),
            ],
            extract.References.Where(reference => reference.From == "csharp:N.M.F(State,int)").Select(reference => (reference.Kind, reference.Name, reference.Line, $"{reference.Qualifier?.Kind} {reference.Qualifier?.Name}".Trim())));
    }

    /// <summary>The parser enters the tool with its English resources alone: no satellite of another language is beside the assemblies a build of it holds.</summary>
    [Fact]
    public void TheParser_EntersTheToolWithItsEnglishResourcesAlone()
    {
        var parser = Path.GetDirectoryName(typeof(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree).Assembly.Location)!;

        Assert.Empty(Directory.EnumerateFiles(parser, "*.resources.dll", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A variable is seen where C# scopes it, and hides a field of its name there alone: a block's local within its
    /// block, an if's pattern variable on through the statements the if stands among, a while's and a loop's within
    /// their statement, a lambda's parameter within the lambda, a local function within its block.
    /// </summary>
    [Fact]
    public void AVariable_IsSeenWhereCSharpScopesIt()
    {
        const string Text = """
            class Board
            {
                private Cell first;

                void Plan(object thing)
                {
                    {
                        Piece first = new Piece();
                        first.Move();
                    }

                    first.Clear();
                    if (thing is Piece found) { }
                    found.Show();
                    while (thing is Piece seen) { seen.Turn(); }
                    seen.Show();
                    foreach (Piece each in Pieces()) { each.Go(); }
                    each.Go();
                    var spin = (Piece first) => first.Spin();
                    first.Spin();
                    { void Inner() { } Inner(); }
                    Inner();
                }
            }
            """;

        var extract = Extractor.Extract(new CodeFileInput("Board.cs", Text));

        Assert.Equal(
            [
                ("Move", 9, CodeQualifierKinds.Type, "Piece"), ("Clear", 12, CodeQualifierKinds.Type, "Cell"), ("Show", 14, CodeQualifierKinds.Type, "Piece"),
                ("Turn", 15, CodeQualifierKinds.Type, "Piece"), ("Show", 16, CodeQualifierKinds.Value, "seen"), ("Pieces", 17, null, null), ("Go", 17, CodeQualifierKinds.Type, "Piece"),
                ("Go", 18, CodeQualifierKinds.Value, "each"), ("Spin", 19, CodeQualifierKinds.Type, "Piece"), ("Spin", 20, CodeQualifierKinds.Type, "Cell"),
                ("Inner", 21, CodeQualifierKinds.Own, "csharp:Board.Plan(object).<Inner>"), ("Inner", 22, null, null),
            ],
            extract.References.Where(reference => reference.Kind == CodeEdgeKinds.Calls).Select(reference => (reference.Name, reference.Line, reference.Qualifier?.Kind, extract.Written(reference.Qualifier))));
    }

    /// <summary>
    /// A member assigned through a name - <c>Checkout.IsEnabled = true</c>, an event's handler added - is a use of the
    /// name too, as a control a markup file declares is reached: the use links to the field the markup's element is.
    /// </summary>
    [Fact]
    public void AMemberAssignedThroughAName_IsAUseOfTheName_ThatReachesAMarkupsField()
    {
        const string Xaml = """
            <UserControl x:Class="Shop.Cart"
                xmlns="http://schemas.microsoft.com/winfx/2009/xaml"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
              <Button x:Name="Checkout" />
            </UserControl>
            """;
        const string CodeBehind = """
            namespace Shop;

            public partial class Cart
            {
                public void Wire()
                {
                    Checkout.IsEnabled = true;
                    Checkout.Click += Pay;
                }

                private void Pay(object sender, object args)
                {
                }
            }
            """;

        var markup = new XmlExtractor().Extract(new CodeFileInput("Views/Cart.xaml", Xaml));
        var code = Extractor.Extract(new CodeFileInput("Views/Cart.xaml.cs", CodeBehind));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("Views/Cart.xaml", "xml", markup), new CodeGraphFile("Views/Cart.xaml.cs", "csharp", code)], TreeRoots.Any);

        Assert.Equal(
            [("IsEnabled", 7, "named Checkout"), ("Checkout", 7, ""), ("Click", 8, "named Checkout"), ("Checkout", 8, ""), ("Pay", 8, "")],
            Uses(code).Select(use => (use.Name, use.Line, use.Qualifier)));
        Assert.Equal(
            [new CodeEdge("csharp:Shop.Cart.Wire()", "xml:Shop.Cart.Checkout", CodeEdgeKinds.Uses, 7, CodeConfidences.Exact), new CodeEdge("csharp:Shop.Cart.Wire()", "xml:Shop.Cart.Checkout", CodeEdgeKinds.Uses, 8, CodeConfidences.Exact)],
            linked.Edges.Where(edge => edge.From == "csharp:Shop.Cart.Wire()" && edge.To.StartsWith("xml:", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A method nested three thousand levels deep - blocks in blocks, parentheses in parentheses - is parsed on a thread
    /// whose stack holds its depth and read whole, in a child given a small stack: a parse on that stack would overflow
    /// it, and end the child.
    /// </summary>
    [Fact]
    public async Task AMethodNestedThreeThousandDeep_IsExtracted()
        => Assert.Equal(new ChildRunAnswer(0, "csharp:C csharp:C.M() calls Of named Value", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(ThreeThousandDeep), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="AMethodNestedThreeThousandDeep_IsExtracted"/>: the nodes read, and the call the innermost block makes.</summary>
    internal static string ThreeThousandDeep() => SmallStack.Run(() =>
    {
        const int Depth = 3_000;
        var text = $"class C\n{{\n    int M()\n    {{\n{new string('{', Depth)} return Value.Of({new string('(', Depth)}1{new string(')', Depth)}); {new string('}', Depth)}\n    }}\n}}\n";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Deep.cs", text));
        var call = extract.References.Single(reference => reference.Kind == CodeEdgeKinds.Calls);

        return $"{string.Join(' ', extract.Nodes.Select(node => node.Id))} {call.Kind} {call.Name} {call.Qualifier!.Kind} {extract.Written(call.Qualifier)}";
    });

    /// <summary>
    /// An extract is never empty without its reason: a file nested deeper than the stack one thread can be given holds -
    /// its depth's stack past what a .NET thread's is counted in - is marked dynamic at the line it nests deepest at, with
    /// how deep it nests and why no thread parses it; nothing is read of it, and nothing is said of it but that.
    /// </summary>
    [Fact]
    public void AnExtractIsNeverEmptyWithoutItsReason()
    {
        const int Braces = 600_000;
        var text = $"class C\n{{\n    void M()\n    {{\n{new string('{', Braces)}\n";
        var extract = Extractor.Extract(new CodeFileInput("src/Deep.cs", text));
        const long Depth = Braces + 2;

        Assert.Empty(extract.Nodes);
        Assert.Empty(extract.References);
        Assert.Equal(
            [
                new ExtractDynamic(5, string.Create(CultureInfo.InvariantCulture, $"the file nests {Depth} levels deep here, which no thread can be given the stack to parse (a call {Depth} levels deep, of {CSharpExtractor.FrameBytes} bytes a level, needs {(Depth * CSharpExtractor.FrameBytes) + DeepCalls.SizedBaseBytes} bytes of stack, and a .NET thread's stack is given as an int count of bytes, at most {int.MaxValue}: no one thread can hold it)"), CSharpExtractor.TooDeep) { Unread = true },
            ],
            extract.Dynamic);
        CodeGraphContract.Signed(Extractor, extract, "src/Deep.cs");
    }

    /// <summary>
    /// Generic types nested any depth, each declaring members and reading the outermost's by its name alone, are read in work
    /// linear in the depth and the names they declare: the names in scope are one table, each type's type parameters and
    /// members pushed where the reading enters it and popped where it leaves it, never every name of the types around one
    /// copied into it - each step counted (<see cref="LinearWork.Holds"/>), never a clock. And each read is still of the
    /// outermost's member, a value, never a type's name, read by the type it is declared with in a nested type's code as in its
    /// own - the table carries each member's declared type and what a collection of it holds; a delegate of one invoked by its
    /// name, and one named <c>_</c>, are that member there too - and each type parameter one, never a type the code names; a
    /// type's members leave scope with it.
    /// </summary>
    [Fact]
    public void GenericTypesNestedDeep_ReadingAnOuterMemberByItsName_AreReadInWorkLinearInTheDepthAndTheNames()
    {
        static string Text(int depth)
            => string.Concat(Enumerable.Range(0, depth).Select(at => string.Create(CultureInfo.InvariantCulture, $"class C{at}<T{at}> {{ static string F{at} = \"f\"; T{at} G{at}; int M{at}() => F0.Length; ")))
                + new string('}', depth);

        static FileExtract Read(string text) => new CSharpExtractor().Extract(new CodeFileInput("src/Nested.cs", text));

        LinearWork.Holds(depth => { var text = Text(depth); return () => Read(text); }, 40, "generic types nested deep, each reading the outermost's member by its name");

        var extract = Read(Text(3));

        // The outermost type reads its own field by the type it is declared with, and each nested one reads it so too.
        var lengths = extract.References.Where(reference => reference.Name == "Length").Select(reference => reference.Qualifier).ToList();
        Assert.Equal([CodeQualifierKinds.Type, CodeQualifierKinds.Type, CodeQualifierKinds.Type], lengths.Select(qualifier => qualifier?.Kind));
        Assert.Equal([lengths[0], lengths[0], lengths[0]], lengths);

        // What a collection a type around it holds gives - its TryGetValue's out value - is read in a nested type's code by the
        // type it holds, as in its own.
        var held = Read("class Outer { static Dictionary<string, Step> Map = new(); string M() => Map.TryGetValue(\"k\", out var step) ? step.Word : \"\"; class Inner { string N() => Map.TryGetValue(\"k\", out var step) ? step.Word : \"\"; } }");
        var words = held.References.Where(reference => reference.Name == "Word").Select(reference => reference.Qualifier).ToList();
        Assert.Equal([CodeQualifierKinds.Type, CodeQualifierKinds.Type], words.Select(qualifier => qualifier?.Kind));
        Assert.Equal([words[0], words[0]], words);

        // A delegate a type around it holds, invoked by its name, is so in a nested type's code as in its own; and a member named
        // _ read there is that member, never a discard.
        var invoked = Read("class Outer { static Action Ran = () => { }; static string _ = \"\"; void M() => Ran(); string P() => _; class Inner { void N() => Ran(); string Q() => _; } }");
        Assert.Equal([(1, "a delegate invoked through 'Ran'"), (1, "a delegate invoked through 'Ran'")], invoked.Dynamic.Select(mark => (mark.Line, mark.Why)));
        Assert.Equal(2, invoked.References.Count(reference => reference.Name == "_"));

        // Each type's type parameter is seen in its code and its nested types', never a type the code names.
        Assert.DoesNotContain(extract.References, reference => reference.Name is "T0" or "T1" or "T2");

        // A type's members leave scope with it: a type read after it reads that name as what it says, a type's here.
        var after = Read("class A { static string F = \"f\"; } class B { int M() => F.Length; }");
        Assert.Equal([("Length", CodeQualifierKinds.Named)], after.References.Where(reference => reference.Name == "Length").Select(reference => (reference.Name, reference.Qualifier?.Kind)));
    }

    /// <summary>
    /// A name read alone in a nested type's code, in a file no compiler binds, is what C# finds first by it: what the nested type
    /// declares - a type, an enum, a method - or inherits, or has in another part, before a member of a type around it, the
    /// nearest of those before the ones further out, and each type's own again once the one that hid it is left.
    /// </summary>
    /// <param name="text">The file the code is in.</param>
    /// <param name="part">Another file, of the other part of a type of it; empty where there is none.</param>
    /// <param name="edges">Each edge from the code, <c>csharp:Outer.Inner.M()</c>, in order.</param>
    [Theory]
    [InlineData("class Based { protected Step Current = new(); } class Outer { static Other Current = new(); class Inner : Based { int M() => Current.Go(); } }", "", "calls csharp:Step.Go()", "uses csharp:Based.Current")]
    [InlineData("partial class Outer { static Other Current = new(); partial class Inner { int M() => Current.Go(); } }", "partial class Outer { partial class Inner { Step Current = new(); } }", "calls csharp:Step.Go()", "uses csharp:Outer.Inner.Current")]
    [InlineData("class Outer { static Other Current = new(); class Inner { static class Current { public static int Go() => 3; } int M() => Current.Go(); } }", "", "calls csharp:Outer.Inner.Current.Go()")]
    [InlineData("class Outer { static string Kind = \"\"; class Inner { enum Kind { A } int M() => (int)Kind.A; } }", "", "uses csharp:Outer.Inner.Kind.A")]
    [InlineData("class Outer { static Func<int> Run = () => 1; class Inner { int Run() => 2; int M() => Run(); } }", "", "calls csharp:Outer.Inner.Run()")]
    [InlineData("class Most { static Other Current = new(); class Outer { static Step Current = new(); class Inner { int M() => Current.Go(); } } }", "", "calls csharp:Step.Go()", "uses csharp:Most.Outer.Current")]
    [InlineData("class Outer { static Step Current = new(); class Hides { static Other Current = new(); int N() => Current.Go(); } class Inner { int M() => Current.Go(); } }", "", "calls csharp:Step.Go()", "uses csharp:Outer.Current")]
    public void ANameReadAloneInANestedType_IsWhatCSharpFindsFirstByIt(string text, string part, params string[] edges)
    {
        var tree = AffectedTree.Of(
            ("src/Outer.cs", text + "\n"),
            ("src/Part.cs", part + "\n"),
            ("src/Values.cs", "class Step { public int Go() => 1; }\nclass Other { public int Go() => 2; }\n"));
        var from = text.StartsWith("class Most", StringComparison.Ordinal) ? "csharp:Most.Outer.Inner.M()" : "csharp:Outer.Inner.M()";

        Assert.Equal(edges, AffectedTree.Out(tree.Queries, from).Select(edge => $"{edge.Kind} {edge.To}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the file declares by a name nearest the code decides where a value may be: a type parameter hides a member further out
    /// and a member a type parameter further out; a method of a nested type's is called by its name, never a delegate a type
    /// around it holds, whether a compiler binds the file or none does; and what a collection a type around it holds gives is not
    /// told where the nested type may inherit another of the name.
    /// </summary>
    [Fact]
    public void WhatTheFileDeclaresNearestTheCode_DecidesWhatANameIs()
    {
        static FileExtract Read(string text) => new CSharpExtractor().Extract(new CodeFileInput("src/Nearest.cs", text));

        Assert.DoesNotContain(Read("class Outer { static string T = \"t\"; class Inner<T> { string M() => T.Word; } }").References, reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "T" });
        Assert.Single(Read("class Outer<T> { class Inner { static string T = \"t\"; int M() => T.Length; } }").References, reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "T" });

        const string Runs = "class Outer { static Func<int> Run = () => 1; class Inner { int Run() => 2; int M() => Run(); } int N() => Run(); }\n";
        Assert.Equal([(1, "a delegate invoked through 'Run'")], Read(Runs).Dynamic.Select(mark => (mark.Line, mark.Why)));
        Assert.Equal([(1, "a delegate invoked through 'Run'")], AffectedTree.BoundExtracts(("src/Nearest.cs", "using System; " + Runs))["src/Nearest.cs"].Dynamic.Select(mark => (mark.Line, mark.Why)));

        var word = Assert.Single(Read("class Outer { static Dictionary<string, Step> Map = new(); class Inner : Based { string M() => Map.TryGetValue(\"k\", out var step) ? step.Word : \"\"; } }").References, reference => reference.Name == "Word");
        Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Value), word.Qualifier);
    }

    /// <summary>
    /// The extension blocks of a class of many fields are read in work linear in the blocks and the fields: a block puts its receiver
    /// alone in the one table of the names in scope, never a copy of every field of its class - each step counted
    /// (<see cref="LinearWork.Holds"/>), never a clock. A receiver hides a field of its name in its block, and is seen in no code past it.
    /// </summary>
    [Fact]
    public void ExtensionBlocksOfAClassOfManyFields_AreReadInWorkLinearInTheBlocksAndTheFields()
    {
        static string Text(int count)
            => "static class Extended { " + string.Concat(Enumerable.Range(0, count).Select(at => string.Create(CultureInfo.InvariantCulture, $"static string F{at} = \"f\"; extension(string word{at}) {{ int M{at}() => word{at}.Length; }} "))) + "}\n";

        static FileExtract Read(string text) => new CSharpExtractor().Extract(new CodeFileInput("src/Extended.cs", text));

        LinearWork.Holds(count => { var text = Text(count); return () => Read(text); }, 40, "extension blocks of a class of as many fields");

        var hidden = Read("static class Extended { static Step word = new(); extension(Other word) { int M() => word.Go(); } static int N() => word.Go(); }");
        Assert.Equal(
            [new ExtractQualifier(CodeQualifierKinds.Type, "Other"), new ExtractQualifier(CodeQualifierKinds.Type, "Step")],
            hidden.References.Where(reference => reference.Name == "Go").Select(reference => reference.Qualifier));
        Assert.Single(hidden.References, reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "word" });
    }

    /// <summary>
    /// In a file no compiler binds, a name with a capital a member is reached through that no type of the file around the code
    /// declares asks for a value of that name where one may be there - a type around the code is written with bases or in parts,
    /// or the file has a <c>using static</c> - and is a type's, of no use, where none may: the link gives the use the member a
    /// base holds, and never a type of the name.
    /// </summary>
    [Fact]
    public void ANameWithACapitalNoSyntaxTellsForAMembersOrATypes_AsksForAValueOfItsName()
    {
        static IReadOnlyList<(string Name, bool Probe)> Asked(string text)
            => [.. new CSharpExtractor().Extract(new CodeFileInput("src/Asks.cs", text)).References.Where(reference => reference is { Kind: CodeEdgeKinds.Uses, Name: "Held" }).Select(reference => (reference.Name, reference.Probe))];

        Assert.Equal([("Held", true)], Asked("class Built : Based { string M() => Held.Word; }"));
        Assert.Equal([("Held", true)], Asked("partial class Built { string M() => Held.Word; }"));
        Assert.Equal([("Held", true)], Asked("using static Based;\nclass Built { string M() => Held.Word; }"));
        Assert.Equal([("Held", true)], Asked("class Around : Based { class Built { string M() => Held.Word; } }"));
        Assert.Equal([("Held", false)], Asked("class Built : Based { static Step Held; string M() => Held.Word; }"));
        Assert.Empty(Asked("class Around { class Built : Based { } string M() => Held.Word; }"));

        var tree = AffectedTree.Of(
            ("src/Based.cs", "public class Based { protected static Step Held = new(); }\npublic class Step { public string Word = \"w\"; }\npublic static class Kept { public static string Word = \"k\"; }\n"),
            ("src/Built.cs", "public class Built : Based { string M() => Held.Word; string N() => Kept.Word; }\n"));

        Assert.Equal([(CodeEdgeKinds.Uses, "csharp:Based.Held"), (CodeEdgeKinds.Uses, "csharp:Step.Word")], AffectedTree.Out(tree.Queries, "csharp:Built.M()").Select(edge => (edge.Kind, edge.To)).Order());
        Assert.Equal([(CodeEdgeKinds.Uses, "csharp:Kept.Word")], AffectedTree.Out(tree.Queries, "csharp:Built.N()").Select(edge => (edge.Kind, edge.To)));
    }

    /// <summary>
    /// Namespaces and types nested four thousand deep are declared whole, on a stack of the reader's own, in a child given a
    /// small stack: a declaration read by recursion would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task DeclarationsNestedFourThousandDeep_AreDeclaredWhole()
        => Assert.Equal(new ChildRunAnswer(0, "4000 7999", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(FourThousandDeclarations), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="DeclarationsNestedFourThousandDeep_AreDeclaredWhole"/>: how many nodes are read, and how long the innermost's qualified name is.</summary>
    internal static string FourThousandDeclarations() => SmallStack.Run(() =>
    {
        const int Half = 2_000;
        var text = string.Concat(Enumerable.Repeat("namespace N { ", Half)) + string.Concat(Enumerable.Repeat("class C { ", Half)) + new string('}', 2 * Half);
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Nested.cs", text));

        return string.Create(CultureInfo.InvariantCulture, $"{extract.Nodes.Count} {extract.Nodes[^1].Qualified.Length}");
    });

    /// <summary>
    /// A type nested in type arguments ten thousand deep is a reference to each, read on a stack of the reader's own, in a
    /// child given a small stack: types mentioned by recursion would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ATypeNestedTenThousandDeep_IsAReferenceToEach()
        => Assert.Equal(new ChildRunAnswer(0, "10000", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(TenThousandTypeArguments), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ATypeNestedTenThousandDeep_IsAReferenceToEach"/>: how many references to the generic type are made.</summary>
    internal static string TenThousandTypeArguments() => SmallStack.Run(() =>
    {
        const int Depth = 10_000;
        var text = $"class Holder {{ {string.Concat(Enumerable.Repeat("List<", Depth))}Item{new string('>', Depth)} held; }}";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Holder.cs", text));

        return extract.References.Count(reference => reference.Name == "List`1").ToString(CultureInfo.InvariantCulture);
    });

    /// <summary>
    /// A summary nested ten thousand elements deep reads as its text, read on a stack of the reader's own, in a child given
    /// a small stack: its elements read by recursion would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ASummaryNestedTenThousandDeep_ReadsAsItsText()
        => Assert.Equal(new ChildRunAnswer(0, "Deep down.", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(TenThousandElements), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ASummaryNestedTenThousandDeep_ReadsAsItsText"/>: the summary the type's node holds.</summary>
    internal static string TenThousandElements() => SmallStack.Run(() =>
    {
        const int Depth = 10_000;
        var text = $"/// <summary>{string.Concat(Enumerable.Repeat("<b>", Depth))}Deep down.{string.Concat(Enumerable.Repeat("</b>", Depth))}</summary>\nclass Deep {{ }}\n";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Deep.cs", text));

        return extract.Nodes.Single().Summary ?? "none";
    });

    /// <summary>
    /// A name of twenty thousand parts a using imports is written whole, read on a loop of the reader's own, in a child
    /// given a small stack: a name written by recursion would overflow it, and end the child.
    /// </summary>
    [Fact]
    public async Task ANameOfTwentyThousandParts_IsWrittenWhole()
        => Assert.Equal(new ChildRunAnswer(0, "39999", ""), await ChildRun.MethodAsync(typeof(CSharpExtractorTests), nameof(TwentyThousandParts), TestContext.Current.CancellationToken));

    /// <summary>The child of <see cref="ANameOfTwentyThousandParts_IsWrittenWhole"/>: how long the import's target is.</summary>
    internal static string TwentyThousandParts() => SmallStack.Run(() =>
    {
        var text = $"using {string.Join('.', Enumerable.Repeat("N", 20_000))};\n";
        var extract = new CSharpExtractor().Extract(new CodeFileInput("src/Using.cs", text));

        return extract.Imports.Single().Target.Length.ToString(CultureInfo.InvariantCulture);
    });
}
