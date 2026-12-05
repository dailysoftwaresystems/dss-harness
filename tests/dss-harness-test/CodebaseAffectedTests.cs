using System.Globalization;
using System.Text;
using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The tests a change affects: what a changed declaration, file or project reaches and what it does not, and the path,
/// the changes and the old side each test is told by. What cannot be told is <see cref="CodebaseAffectedDoubtTests"/>'s.
/// </summary>
public sealed class CodebaseAffectedTests
{
    private const string Cart = "src/Cart.cs";

    // ---- Declarations ----

    /// <summary>
    /// A member's change is followed to what calls it, and to what reads or writes it - a field, a property, a constant -
    /// and to nothing else of its type. A value's own field and property are read by what makes the value too, by equality
    /// or a serializer; its type's own constant and static field are not.
    /// </summary>
    [Theory]
    [InlineData("Add()", "Adds")]
    [InlineData("Count", "Adds,HasRoom,Starts")]
    [InlineData("Most", "HasRoom")]
    [InlineData("Made", "Counts")]
    [InlineData("_count", "Adds,HasRoom,Starts")]
    [InlineData("Alone()", "")]
    public void AMember_IsFollowedToWhatCallsReadsOrWritesIt(string member, string tests)
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart
                {
                    public const int Most = 5;
                    public static int Made;
                    private int _count;
                    public int Count => _count;
                    public void Add() { _count++; }
                    public int Room() => Most - Count;
                    public void Alone() { }
                }
                """),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    [Fact] public void Adds() { var cart = new Cart(); cart.Add(); Assert.Equal(1, cart.Count); }
                    [Fact] public void HasRoom() { Assert.Equal(5, new Cart().Room()); }
                    [Fact] public void Starts() { Assert.NotNull(new Cart()); }
                    [Fact] public void Counts() { Assert.Equal(0, Cart.Made); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(Tests("CartTests", tests), AffectedTree.Named(tree.Affected(Cart, $"csharp:Shop.Cart.{member}").Tests));
    }

    /// <summary>
    /// A type's own lines, what is made with it - a constructor, a field's initializer - and what disposes of it are
    /// followed to whatever makes or names it, to the types built on it, and to the tests of each; a test that calls its
    /// static member alone is reached only by its own lines, which change all it declares.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Cart", "Boxes,Makes,Names,Sums")]
    [InlineData("csharp:Shop.Cart.Cart()", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart._lines", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart.Dispose()", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Cart.Sum()", "Sums")]
    [InlineData("csharp:Shop.Line", "Boxes,Makes,Names")]
    [InlineData("csharp:Shop.Line.Line()", "Boxes,Makes,Names")]
    public void AType_IsFollowedToWhatMakesOrNamesIt(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart : IDisposable
                {
                    private readonly Line _lines = new();
                    public Cart() { }
                    public void Dispose() { }
                    public static int Sum() => 1;
                }

                public class Box : Cart { }
                """),
            ("src/Line.cs", "namespace Shop;\n\npublic class Line { public Line() { } }\n"),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    [Fact] public void Makes() { using var cart = new Cart(); }
                    [Fact] public void Names() { Assert.IsType<Cart>(null); }
                    [Fact] public void Boxes() { _ = new Box(); }
                    [Fact] public void Sums() { Assert.Equal(1, Cart.Sum()); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(Tests("CartTests", tests), AffectedTree.Named(tree.Affected(Cart, changed).Tests));
    }

    /// <summary>
    /// What C# runs by a contract and by no name the code writes - an operator, a conversion, an indexer, what a
    /// <c>foreach</c> calls, a value's text - is followed to whatever makes or names its type, as its constructor is: no
    /// reference names it, so with no such step a change to it would reach no test.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Money.operator +(Money,Money)")]
    [InlineData("csharp:Shop.Money.implicit operator int(Money)")]
    [InlineData("csharp:Shop.Money.this[int]")]
    [InlineData("csharp:Shop.Money.GetEnumerator()")]
    [InlineData("csharp:Shop.Money.ToString()")]
    public void WhatTheLanguageRunsByNoName_IsFollowedToWhatMakesOrNamesItsType(string changed)
    {
        var tree = AffectedTree.Of(
            ("src/Money.cs", """
                namespace Shop;

                public class Money
                {
                    public int Cents;
                    public static Money operator +(Money left, Money right) => left;
                    public static implicit operator int(Money money) => money.Cents;
                    public int this[int at] => Cents;
                    public IEnumerator<int> GetEnumerator() { yield return Cents; }
                    public override string ToString() => string.Empty;
                }
                """),
            ("tests/MoneyTests.cs", """
                using Shop;

                public class MoneyTests
                {
                    [Fact] public void Adds() { var sum = new Money() + new Money(); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(["csharp:MoneyTests.Adds()"], AffectedTree.Named(tree.Affected("src/Money.cs", changed).Tests));
    }

    /// <summary>
    /// A test another function than <c>main</c> declares is run where that function is called, so what it reaches leads on
    /// to each test file whose <c>main</c> calls it, in another file too - and to no other test file.
    /// </summary>
    [Fact]
    public void ATestASharedFunctionDeclares_IsRunWhereThatFunctionIsCalled()
    {
        var tree = AffectedTree.Of(
            ("lib/store.dart", "class Store {\n  void add(int value) {}\n}\n"),
            ("test/store_checks.dart", "import 'package:test/test.dart';\nimport '../lib/store.dart';\n\nvoid checksStore(Store Function() make) {\n  test('adds', () { make().add(1); });\n}\n"),
            ("test/memory_store_test.dart", "import 'store_checks.dart';\nimport '../lib/store.dart';\n\nvoid main() {\n  checksStore(() => Store());\n}\n"),
            ("test/other_test.dart", "import 'package:test/test.dart';\n\nvoid main() {\n  test('other', () {});\n}\n"));

        Assert.Equal(
            ["dart:test/memory_store_test.dart.main", "dart:test/store_checks.dart.checksStore.'adds'"],
            AffectedTree.Named(tree.Affected("lib/store.dart", "dart:lib/store.dart.Store.add").Tests));
    }

    /// <summary>What a type runs for all of it and for no value, its static constructor, is of everything it declares, whatever makes it or not.</summary>
    [Fact]
    public void AStaticConstructor_IsOfEverythingItsTypeDeclares()
    {
        var tree = AffectedTree.Of(
            (Cart, "public class Cart { static Cart() { } public static int Sum() => 1; }\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Sums() { Assert.Equal(1, Cart.Sum()); } [Fact] public void Other() { } }\n"));

        Assert.Equal(["csharp:CartTests.Sums()"], AffectedTree.Named(tree.Affected(Cart, "csharp:Cart.static Cart()").Tests));
    }

    /// <summary>
    /// A change of what a call may come to is one for the caller: an override's for its base's callers, and what answers an
    /// interface's member for that member's. It is none for another override, nor for what answers the same member
    /// elsewhere. A change of the base's own member is one for each override too, for its signature is theirs.
    /// </summary>
    [Theory]
    [InlineData("csharp:Shop.Round.Area()", "Asks,Rounds")]
    [InlineData("csharp:Shop.Square.Area()", "Asks,Squares")]
    [InlineData("csharp:Shop.Shape.Area()", "Asks,Rounds,Squares")]
    [InlineData("csharp:Shop.File.Save()", "Files,Saves")]
    [InlineData("csharp:Shop.IStore.Save()", "Disks,Files,Saves")]
    public void WhatAnswersForAMember_IsFollowedToItsCallers_AndToNothingElseThatAnswers(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("src/Shapes.cs", """
                namespace Shop;

                public abstract class Shape { public abstract int Area(); }
                public class Round : Shape { public override int Area() => 3; }
                public class Square : Shape { public override int Area() => 4; }

                public interface IStore { void Save(); }
                public class File : IStore { public void Save() { } }
                public class Disk : IStore { public void Save() { } }

                public static class Asking
                {
                    public static int Ask(Shape shape) => shape.Area();
                    public static void Store(IStore store) { store.Save(); }
                }
                """),
            ("tests/ShapeTests.cs", """
                using Shop;

                public class ShapeTests
                {
                    [Fact] public void Asks() { Asking.Ask(null!); }
                    [Fact] public void Rounds() { var round = new Round(); round.Area(); }
                    [Fact] public void Squares() { var square = new Square(); square.Area(); }
                    [Fact] public void Saves() { Asking.Store(null!); }
                    [Fact] public void Files() { var file = new File(); file.Save(); }
                    [Fact] public void Disks() { var disk = new Disk(); disk.Save(); }
                }
                """));

        Assert.Equal(Tests("ShapeTests", tests), AffectedTree.Named(tree.Affected("src/Shapes.cs", changed).Tests));
    }

    /// <summary>
    /// What a value holds is read by what names none of it - its text, its equality, a serializer - so what a property's or
    /// a field's code calls or reads is followed to what makes the value. A method's, and a property's of the type itself,
    /// is followed to what names that alone, and so is the type one is of.
    /// </summary>
    [Theory]
    [InlineData("src/Sums.cs", "csharp:Sums.Sum()", "Prints")]
    [InlineData("data/cart.txt", null, "Prints")]
    [InlineData("src/Sums.cs", "csharp:Sums.Most()", "")]
    [InlineData("src/Sums.cs", "csharp:Sums.Text()", "")]
    [InlineData("src/Line.cs", "csharp:Line", "Lines")]
    public void WhatAValueHolds_IsFollowedToWhatMakesIt(string path, string? changed, string tests)
    {
        var tree = AffectedTree.Of(
            (Cart, """
                public record Cart
                {
                    private Line? _line;
                    public int Total => Sums.Sum();
                    public string Read => System.IO.File.ReadAllText("data/cart.txt");
                    public static int Most => Sums.Most();
                    public string Text() => Sums.Text();
                }
                """),
            ("src/Line.cs", "public class Line { }\n"),
            ("src/Sums.cs", "public static class Sums { public static int Sum() => 1; public static int Most() => 2; public static string Text() => string.Empty; }\n"),
            ("data/cart.txt", "text\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Prints() { new Cart().ToString(); } [Fact] public void Lines() { _ = new Line(); } [Fact] public void Other() { } }\n"));

        Assert.Equal(Tests("CartTests", tests), AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>The parts of one type are one: a change of either is one for what makes it, and so is one of a half of a partial method, its halves in two files or in one.</summary>
    [Theory]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart")]
    [InlineData("src/Cart.More.cs", "csharp:Shop.Cart")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Saved()")]
    [InlineData("src/Cart.More.cs", "csharp:Shop.Cart.Saved()")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Loaded()")]
    [InlineData("src/Cart.cs", "csharp:Shop.Cart.Loaded()~2")]
    public void ATypesParts_AreOne(string path, string changed)
    {
        var tree = AffectedTree.Of(
            (Cart, "namespace Shop;\n\npublic partial class Cart { public void Save() { Saved(); Loaded(); }\npartial void Saved();\npartial void Loaded();\npartial void Loaded() { } }\n"),
            ("src/Cart.More.cs", "namespace Shop;\n\npublic partial class Cart { partial void Saved() { } }\n"),
            ("tests/CartTests.cs", "using Shop;\n\npublic class CartTests { [Fact] public void Saves() { var cart = new Cart(); cart.Save(); } }\n"));

        Assert.Equal(["csharp:CartTests.Saves()"], AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    // ---- What a test is run with ----

    /// <summary>
    /// A test that changed selects itself, and its class, changed or added, each of its tests. What its class is made, begun
    /// and ended with - its constructor, a field it makes, <c>Dispose</c>, a fixture it takes, a collection it is of, a class
    /// it is built on - selects every test of the class, and a helper those alone that call it.
    /// </summary>
    [Theory]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.One()", "One")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.CartTests()", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Dispose()", "One,Two")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Help()", "Two")]
    [InlineData("tests/Support.cs", "csharp:Folder.Folder()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Server.Server()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Database.Database()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Based.Based()", "One,Two")]
    [InlineData("tests/Support.cs", "csharp:Based.Ask()", "One")]
    public void WhatATestIsRunWith_SelectsItsWholeClass_AndAHelperWhatCallsIt(string path, string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("tests/Support.cs", """
                public class Folder { public Folder() { } }
                public class Server { public Server() { } }
                public class Database { public Database() { } }
                public abstract class Based { protected Based() { } protected void Ask() { } }

                [CollectionDefinition("data")]
                public class Data : ICollectionFixture<Database> { }
                """),
            ("tests/CartTests.cs", """
                [Collection("data")]
                public class CartTests : Based, IClassFixture<Server>, IDisposable
                {
                    private readonly Folder _folder = new();
                    public CartTests() { }
                    [Fact] public void One() { Ask(); }
                    [Theory] public void Two(int number) { Help(); }
                    private void Help() { }
                    public void Dispose() { }
                }
                """),
            ("tests/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"));

        var expected = tests.Split(',').Select(name => name == "Two" ? "csharp:CartTests.Two(int)" : $"csharp:CartTests.{name}()");

        Assert.Equal(expected, AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>
    /// A test a base class of another file declares is run by each class built on it that a runner makes - itself where it
    /// may be, one built on one of those, and no abstract one - so a change of it, or of what it calls, is one for each, and
    /// a change of what one of them is made with for that one's alone.
    /// </summary>
    [Fact]
    public void ATestABaseDeclares_IsRunByEachClassBuiltOnIt()
    {
        var tree = AffectedTree.Of(
            (Cart, "namespace Shop;\n\npublic class Cart { public void Add() { } }\n"),
            ("tests/Base.cs", "using Shop;\n\npublic abstract class CartCase { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } }\n"),
            ("tests/Plain.cs", "namespace Plain;\n\npublic class Outer { public class CartTests : CartCase { public CartTests() { } [Fact] public void Own() { } } }\n"),
            ("tests/Between.cs", "public abstract class Between : CartCase { }\n"),
            ("tests/Last.Two.cs", "public partial class LastTests { }\n"),
            ("tests/Last.cs", "public partial class LastTests : Between { }\n"));

        var affected = tree.Affected(Cart, "csharp:Shop.Cart.Add()");

        Assert.Equal(["csharp:LastTests runs csharp:CartCase.Adds()", "csharp:Plain.Outer.CartTests runs csharp:CartCase.Adds()"], AffectedTree.Named(affected.Tests));
        Assert.Equal(
            ["csharp:Plain.Outer.CartTests runs csharp:CartCase.Adds()", "csharp:Plain.Outer.CartTests.Own()"],
            AffectedTree.Named(tree.Affected("tests/Plain.cs", "csharp:Plain.Outer.CartTests.CartTests()").Tests));

        // Each says what a runner's listing names it by: its own name, and the type that runs it - its scope, the types
        // around it, and the files it is in.
        var nested = affected.Tests.Single(test => test.RunBy == "csharp:Plain.Outer.CartTests");
        Assert.Equal(("Adds", "CartCase.Adds", "tests/Base.cs", 3, 3, "Plain"), (nested.Listed.Name, nested.Qualified, nested.Path, nested.Start, nested.End, nested.Scope));
        Assert.Equal(["Outer", "CartTests"], nested.Types);
        Assert.Equal(["tests/Plain.cs"], nested.Files);

        var last = affected.Tests.Single(test => test.RunBy == "csharp:LastTests");
        Assert.Null(last.Scope);
        Assert.Equal(["LastTests"], last.Types);
        Assert.Equal(["tests/Last.Two.cs", "tests/Last.cs"], last.Files);
    }

    /// <summary>
    /// An override with no mark of its own is what the mark of what it overrides says, however many are between, as a test
    /// framework reads it: a test of its type and of each built on it, or what each of their tests is begun with. An
    /// override of what has no mark is neither.
    /// </summary>
    [Theory]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Adds()", "Adds")]
    [InlineData("src/Calls.cs", "csharp:Calls.Adding()", "Adds")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Begin()", "Adds,Own")]
    [InlineData("tests/CartTests.cs", "csharp:CartTests.Help()", "")]
    public void AnOverrideWithNoMark_IsWhatTheMarkOfWhatItOverridesSays(string path, string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("src/Calls.cs", "public static class Calls { public static void Adding() { } }\n"),
            ("tests/Based.cs", """
                public abstract class Based
                {
                    [SetUp] public virtual void Begin() { }
                    [Test] public virtual void Adds() { }
                    [Test] public void Own() { }
                    public virtual void Help() { }
                }

                public abstract class Between : Based { public override void Adds() { } }
                """),
            ("tests/CartTests.cs", """
                public class CartTests : Between
                {
                    public override void Begin() { }
                    public override void Adds() { Calls.Adding(); }
                    public override void Help() { }
                }

                public class LastTests : CartTests { }
                """),
            ("tests/OtherTests.cs", "public class OtherTests : Between { }\n"));

        var run = tests.Split(',', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            run.Select(name => $"csharp:CartTests runs csharp:Based.{name}()").Concat(run.Select(name => $"csharp:LastTests runs csharp:Based.{name}()")),
            AffectedTree.Named(tree.Affected(path, changed).Tests));
    }

    /// <summary>
    /// A test no type declares is run by itself, whatever file it is of. A group's own lines and what runs around its tests
    /// are run with each of them, what a test calls with that one alone, and what the file does outside them with all.
    /// </summary>
    [Fact]
    public void ATestInAGroup_IsRunWithWhatItsGroupsDo()
    {
        const string Path = "test/cart.test.js";

        var tree = AffectedTree.Of(
            ("src/cart.js", "export function add() {}\nexport function begin() {}\nexport function set() {}\n"),
            (Path, """
                import { add, begin, set } from '../src/cart.js';
                import { describe, test, beforeEach } from 'vitest';

                set();

                describe('a cart', () => {
                  beforeEach(() => begin());
                  test('adds', () => add());
                  test('is empty', () => {});
                });

                test('alone', () => {});
                """));

        const string Adds = $"javascript:{Path}.'a cart'.'adds'";
        const string Empty = $"javascript:{Path}.'a cart'.'is empty'";
        const string Alone = $"javascript:{Path}.'alone'";

        Assert.Equal([Adds], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.add").Tests));
        Assert.Equal([Adds, Empty], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.begin").Tests));
        Assert.Equal([Adds, Empty], AffectedTree.Named(tree.Affected(Path, $"javascript:{Path}.'a cart'").Tests));
        Assert.Equal([Adds, Empty, Alone], AffectedTree.Named(tree.Affected("src/cart.js", "javascript:src/cart.js.set").Tests));

        var adds = Assert.Single(tree.Affected(Path, Adds).Tests);
        Assert.Equal((null, Path, Path, 8, 8), (adds.RunBy, adds.Scope, adds.Path, adds.Start, adds.End));
        Assert.Equal(["a cart"], adds.Listed.Groups);
        Assert.Empty(adds.Types);
        Assert.Equal([Path], adds.Files);
    }

    /// <summary>
    /// What an implementation says is run with what it is declared in is of that, whatever it is: of a group's tests where
    /// the group declares it, and, in neither a group nor a type, of everything its file declares.
    /// </summary>
    [Theory]
    [InlineData("toy:begin", "toy:one")]
    [InlineData("toy:set", "toy:one,toy:two")]
    [InlineData("toy:help", "")]
    public void WhatIsRunWithItsHolder_IsOfAGroupOrAFileToo(string changed, string tests)
    {
        static ExtractNode Member(string name) => new($"toy:{name}", CodeNodeKinds.Member, name, name, 1, 1, name);

        var listed = new ExtractTest([]);
        var tree = AffectedTree.Of().With(("tests.toy", new FileExtract(
        [
            Member("group") with { Test = true },
            Member("begin") with { Parent = "toy:group", WithHolder = true },
            Member("help") with { Parent = "toy:group" },
            Member("one") with { Parent = "toy:group", Test = true, Listed = listed },
            Member("two") with { Test = true, Listed = listed },
            Member("set") with { WithHolder = true },
        ])));

        Assert.Equal(tests.Split(',', StringSplitOptions.RemoveEmptyEntries), AffectedTree.Named(tree.Affected("tests.toy", changed).Tests));
    }

    /// <summary>What is run for a whole project - a module's initializer, a type run before every test - selects every test of the project and no other's, and, in none, every test.</summary>
    [Fact]
    public void WhatIsRunForAProject_SelectsItsTests()
    {
        const string Starts = "using System.Runtime.CompilerServices;\n\ninternal static class Starts { [ModuleInitializer] internal static void Run() { Helps(); } private static void Helps() { } }\n";
        var tests = ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n");
        var others = ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n");

        var tree = AffectedTree.Of(("a/A.csproj", Project()), ("a/Starts.cs", Starts), tests, ("b/B.csproj", Project()), others);

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(tree.Affected("a/Starts.cs", "csharp:Starts.Helps()").Tests));
        Assert.Equal(["csharp:ATests.A()", "csharp:BTests.B()"], AffectedTree.Named(AffectedTree.Of(("a/Starts.cs", Starts), tests, others).Affected("a/Starts.cs", "csharp:Starts.Helps()").Tests));
    }

    // ---- Files ----

    /// <summary>
    /// Lines of a file outside its declarations are of what loading it does, so a change of them is one of everything it
    /// declares, and of each file that loads it, on and on. A change of a declaration is none of either, and neither is one
    /// of a file that nothing loads.
    /// </summary>
    [Fact]
    public void AFilesOwnLines_AreFollowedToWhatLoadsIt()
    {
        var tree = AffectedTree.Of(
            ("src/low.js", "import './other.js';\nexport function low() {}\nexport function unused() {}\n"),
            ("src/mid.js", "import { low } from './low.js';\nexport function mid() {}\n"),
            ("src/other.js", "export function other() {}\n"),
            ("test/mid.test.js", "import { mid } from '../src/mid.js';\nimport { test } from 'vitest';\ntest('mid', () => mid());\n"),
            ("test/low.test.js", "import { low } from '../src/low.js';\nimport { test } from 'vitest';\ntest('low', () => low());\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));

        Assert.Equal(["javascript:test/low.test.js.'low'", "javascript:test/mid.test.js.'mid'"], AffectedTree.Named(tree.Affected("src/low.js").Tests));
        Assert.Equal(["javascript:test/low.test.js.'low'"], AffectedTree.Named(tree.Affected("src/low.js", "javascript:src/low.js.low").Tests));
        Assert.Empty(tree.Affected("src/low.js", "javascript:src/low.js.unused").Tests);
        Assert.Equal(["javascript:test/mid.test.js.'mid'"], AffectedTree.Named(tree.Affected("src/mid.js").Tests));
    }

    /// <summary>
    /// What a file's top does is of loading it wherever what it calls is reached, and a macro is of its whole file, and of
    /// each that takes that in, whether or not a reference of it is seen.
    /// </summary>
    [Fact]
    public void WhatLoadingAFileDoes_AndAMacro_AreOfEachFileThatLoadsTheirs()
    {
        var script = AffectedTree.Of(
            ("src/set.js", "export function set() {}\n"),
            ("src/mid.js", "import { set } from './set.js';\nset();\nexport function mid() {}\n"),
            ("test/mid.test.js", "import { mid } from '../src/mid.js';\nimport { test } from 'vitest';\ntest('mid', () => {});\n"));

        Assert.Equal(["javascript:test/mid.test.js.'mid'"], AffectedTree.Named(script.Affected("src/set.js", "javascript:src/set.js.set").Tests));

        var header = AffectedTree.Of(
            ("src/size.h", "#pragma once\n#define WIDE 1\nint size();\n"),
            ("tests/size_test.cpp", "#include <gtest/gtest.h>\n#include \"../src/size.h\"\n#if WIDE\nTEST(Size, IsWide) { }\n#endif\n"),
            ("tests/other_test.cpp", "#include <gtest/gtest.h>\nTEST(Other, IsNone) { }\n"));

        var macro = Assert.Single(header.Queries.InFile("src/size.h"), id => id.EndsWith("WIDE", StringComparison.Ordinal));

        Assert.Equal(["cpp:tests/size_test.cpp:Size.IsWide"], AffectedTree.Named(header.Affected("src/size.h", macro).Tests));
    }

    /// <summary>
    /// A file that is no code is followed from its text: to what reads it, through a set of files it is in, and to what
    /// imports it, which is changed whole, and, where that hands on what it imports, each that imports it in turn - a
    /// module that only exports others' is code like any other. A change of a declaration of code is none for what
    /// imports it, whatever that hands on.
    /// </summary>
    [Fact]
    public void AFilesText_IsFollowedToWhatReadsOrImportsIt()
    {
        var tree = AffectedTree.Of(
            ("data/a.json", "{ \"a\": 1 }\n"),
            ("data/b.json", "{ \"b\": 1 }\n"),
            ("src/kept.js", "import a from '../data/a.json';\nexport function kept() {}\n"),
            ("src/handed.js", "export { default as b } from '../data/b.json';\nexport function other() {}\n"),
            ("src/all.js", "export * from './kept.js';\nexport * from './handed.js';\n"),
            ("test/all.test.js", "import { kept } from '../src/all.js';\nimport { test } from 'vitest';\ntest('all', () => {});\n"),
            ("test/kept.test.js", "import { kept } from '../src/kept.js';\nimport { test } from 'vitest';\ntest('kept', () => kept());\n"),
            ("test/handed.test.js", "import { b } from '../src/handed.js';\nimport { test } from 'vitest';\ntest('handed', () => {});\n"),
            ("test/reads.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('reads', () => fs.readFileSync('data/a.json'));\n"),
            ("test/lists.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('lists', () => fs.readdirSync('data'));\n"));

        Assert.Equal(
            ["javascript:test/kept.test.js.'kept'", "javascript:test/lists.test.js.'lists'", "javascript:test/reads.test.js.'reads'"],
            AffectedTree.Named(tree.Affected("data/a.json").Tests));
        Assert.Equal(
            ["javascript:test/all.test.js.'all'", "javascript:test/handed.test.js.'handed'", "javascript:test/lists.test.js.'lists'"],
            AffectedTree.Named(tree.Affected("data/b.json").Tests));
        Assert.Empty(tree.Affected("src/handed.js", "javascript:src/handed.js.other").Tests);

        // A key of the file is its text too.
        Assert.Equal(
            ["javascript:test/kept.test.js.'kept'", "javascript:test/lists.test.js.'lists'", "javascript:test/reads.test.js.'reads'"],
            AffectedTree.Named(tree.Affected("data/a.json", "json:data/a.json#a").Tests));
    }

    /// <summary>A part of a document, or of a data file, that names what changed is its file's text, so what reads that file is reached.</summary>
    [Theory]
    [InlineData(CodeNodeKinds.Section, null)]
    [InlineData(CodeNodeKinds.Member, CodeSubKinds.Key)]
    public void APartOfADocumentOrOfData_IsItsFilesText(string kind, string? subKind)
    {
        var tree = AffectedTree.Of(("tests/ReadTests.cs", "public class ReadTests { [Fact] public void Reads() { System.IO.File.ReadAllText(\"data/part.toy\"); } [Fact] public void Other() { } }\n"))
            .With(
                ("src/named.toy", new FileExtract([new ExtractNode("toy:Named", CodeNodeKinds.Member, "Named", "Named", 1, 1, "Named")])),
                ("data/part.toy", new FileExtract([new ExtractNode("toy:part", kind, "part", "part", 1, 1, "part") { SubKind = subKind }])
                {
                    References = [new ExtractReference("toy:part", CodeEdgeKinds.Uses, "Named", 1)],
                }));

        Assert.Equal(["csharp:ReadTests.Reads()"], AffectedTree.Named(tree.Affected("src/named.toy", "toy:Named").Tests));
    }

    /// <summary>A part of a style sheet that a file of code holds is of loading that file, as the rest of it is: what imports the component is reached, and nothing else.</summary>
    [Fact]
    public void AStyleOfAComponent_IsOfWhatImportsIt()
    {
        var tree = AffectedTree.Of(
            ("src/Cart.vue", "<template>\n  <p>one</p>\n</template>\n<style>\n.total { color: red; }\n</style>\n"),
            ("test/cart.test.js", "import Cart from '../src/Cart.vue';\nimport { mount } from '@vue/test-utils';\nimport { test } from 'vitest';\ntest('shows', () => mount(Cart));\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));

        Assert.Equal(["javascript:test/cart.test.js.'shows'"], AffectedTree.Named(tree.Affected("src/Cart.vue", "vue:src/Cart.vue#.total").Tests));
    }

    /// <summary>A file that is added or taken out is in each folder and pattern it stands in, as what a test reads there says.</summary>
    [Fact]
    public void AFileAddedOrTakenOut_IsFollowedToWhatReadsItsFolder()
    {
        var before = AffectedTree.Of(
            ("data/first.json", "{}\n"),
            ("test/lists.test.js", "import fs from 'node:fs';\nimport { test } from 'vitest';\ntest('lists', () => fs.readdirSync('data'));\n"),
            ("test/none.test.js", "import { test } from 'vitest';\ntest('none', () => {});\n"));
        var after = before.With(("data/deep/second.json", "{}\n"));

        Assert.Equal(["javascript:test/lists.test.js.'lists'"], AffectedTree.Named(after.AffectedSince(before, new GraphAffecting("data/deep/second.json")).Tests));
        Assert.Equal(["javascript:test/lists.test.js.'lists'"], AffectedTree.Named(after.AffectedWithout(before, "data/deep/second.json").Tests));

        // Its path alone says what it was in, though nothing says what it was: what reached it otherwise is in doubt.
        Assert.Equal(["javascript:test/lists.test.js.'lists'"], AffectedTree.Named(before.Affected("data/deep/second.json").Tests));
    }

    /// <summary>
    /// What a file imports for others is theirs: a project's global using is of each test of the project, and where no
    /// project holds it, of the whole of its language; an import of every file below a folder is of those alone.
    /// </summary>
    [Fact]
    public void AnImportMadeForOtherFiles_IsOfThose()
    {
        var tests = ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n");
        var usings = ("a/Usings.cs", "global using System.Text;\n");
        var others = ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n");

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(AffectedTree.Of(("a/A.csproj", Project()), usings, tests, ("b/B.csproj", Project()), others).Affected("a/Usings.cs").Tests));
        Assert.Equal(["csharp:ATests.A()", "csharp:BTests.B()"], AffectedTree.Named(AffectedTree.Of(usings, tests, others).Affected("a/Usings.cs").Tests));

        var pages = AffectedTree.Of(
            ("Shop/_Imports.razor", "@using Shop.Data\n@namespace Shop\n"),
            ("Shop/Pages/Cart.razor", "<p>cart</p>\n"),
            ("Other/Box.razor", "<p>box</p>\n"),
            ("tests/PageTests.cs", "public class PageTests { [Fact] public void Shows() { _ = new Shop.Pages.Cart(); } [Fact] public void Boxes() { _ = new Other.Box(); } }\n"));

        Assert.Equal(["csharp:PageTests.Shows()"], AffectedTree.Named(pages.Affected("Shop/_Imports.razor").Tests));
    }

    // ---- Projects ----

    /// <summary>
    /// A project's own file selects its tests, and those of each project built on it, on and on - by their folders, and by
    /// the files each takes in from elsewhere - and no other's. What it is built by is its too: a file it imports or is
    /// given by its folder, but none it only takes in. A solution builds nothing: what is built on a project is never one,
    /// and its own lines are of each project it names.
    /// </summary>
    [Theory]
    [InlineData("src/Core/Core.csproj", "Core,Linked,Tool")]
    [InlineData("src/Tool/Tool.csproj", "Linked,Tool")]
    [InlineData("tests/Core/Core.Tests.csproj", "Core")]
    [InlineData("build/shared.props", "Linked,Tool")]
    [InlineData("Directory.Build.props", "Core,Linked,Other,Tool")]
    [InlineData("data/taken.txt", "")]
    [InlineData("All.slnx", "Linked,Other,Tool")]
    public void AProject_SelectsItsTests_AndThoseOfEachBuiltOnIt(string changed, string tests)
    {
        var tree = AffectedTree.Of(
            ("Directory.Build.props", "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>\n"),
            ("build/shared.props", "<Project><PropertyGroup><A>1</A></PropertyGroup></Project>\n"),
            ("All.slnx", "<Solution><Project Path=\"tests/Tool/Tool.Tests.csproj\" /><Project Path=\"tests/Other/Other.Tests.csproj\" /></Solution>\n"),
            ("src/Core/Core.csproj", Project("""<EmbeddedResource Include="../../data/taken.txt" />""")),
            ("data/taken.txt", "text\n"),
            ("src/Tool/Tool.csproj", Project("""<ProjectReference Include="../Core/Core.csproj" />""")),
            ("tests/Core/Core.Tests.csproj", Project("""<ProjectReference Include="../../src/Core/Core.csproj" />""")),
            ("tests/Core/CoreTests.cs", "public class CoreTests { [Fact] public void Core() { } }\n"),
            ("tests/Tool/Tool.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><Import Project=\"../../build/shared.props\" /><ItemGroup><ProjectReference Include=\"../../src/Tool/Tool.csproj\" /><Compile Include=\"../../shared/LinkedTests.cs\" /></ItemGroup></Project>\n"),
            ("tests/Tool/Deep/ToolTests.cs", "public class ToolTests { [Fact] public void Tool() { } }\n"),
            ("shared/LinkedTests.cs", "public class LinkedTests { [Fact] public void Linked() { } }\n"),
            ("tests/Other/Other.Tests.csproj", Project()),
            ("tests/Other/OtherTests.cs", "public class OtherTests { [Fact] public void Other() { } }\n"));

        var expected = tests.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{name}Tests.{name}()");
        var affected = tree.Affected(changed);

        // A file a project only takes in is told by that, and by no test.
        string[] taking = changed == "data/taken.txt" ? ["src/Core/Core.csproj"] : [];

        Assert.Equal(expected, AffectedTree.Named(affected.Tests));
        Assert.Equal(taking, affected.Untested.SelectMany(affected.ReachedBy).Select(step => step.Name));
    }

    /// <summary>The tests of the files a project takes in by a pattern are its own, as they are each other project's that takes them in, and none of one that does not.</summary>
    [Theory]
    [InlineData("a/A.csproj", "One,Two")]
    [InlineData("b/B.csproj", "One,Two")]
    [InlineData("c/C.csproj", "")]
    public void AProject_SelectsTheTestsOfTheFilesAPatternTakesIn(string changed, string tests)
    {
        const string Shared = """<Compile Include="../shared/*Tests.cs" />""";

        var tree = AffectedTree.Of(
            ("a/A.csproj", Project(Shared)),
            ("b/B.csproj", Project(Shared)),
            ("c/C.csproj", Project()),
            ("shared/OneTests.cs", "public class OneTests { [Fact] public void One() { } }\n"),
            ("shared/TwoTests.cs", "public class TwoTests { [Fact] public void Two() { } }\n"),
            ("shared/Helper.cs", "public class Helper { }\n"),
            ("shared/deep/DeepTests.cs", "public class DeepTests { [Fact] public void Deep() { } }\n"));

        Assert.Equal(tests.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{name}Tests.{name}()"), AffectedTree.Named(tree.Affected(changed).Tests));
    }

    // ---- What was there before ----

    /// <summary>
    /// What a change takes out is followed from what reached it before: its callers, what it answered for, what it was
    /// built on - and what another change of the same took out is gone through to what is left. What the view still holds
    /// is none of it.
    /// </summary>
    [Fact]
    public void WhatIsTakenOut_IsFollowedFromWhatReachedItBefore()
    {
        const string Shapes = "src/Shapes.cs";
        const string Asking = "public static class Asking { public static int Ask(Shape shape) => shape.Area(); public static int Size() => Sizing.Size(); }\n";

        var before = AffectedTree.Of(
            (Shapes, """
                public abstract class Shape { public virtual int Area() => 0; }
                public class Round : Shape { public override int Area() => 3; }
                public static class Sizing { public static int Size() => 1; }
                """),
            ("src/Asking.cs", Asking),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(null!); } [Fact] public void Sizes() { Asking.Size(); } [Fact] public void Other() { } }\n"));

        // An override, which no reference reaches: the base's callers are answered otherwise.
        var plain = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { }\npublic static class Sizing { public static int Size() => 1; }\n"));
        Assert.Empty(plain.Affected(Shapes, "csharp:Round.Area()").Tests);
        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(before.AffectedWithout(plain, Shapes, "csharp:Round.Area()").Tests));

        // A type and, with it, what it declared; the file around what still stands.
        var unsized = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { public override int Area() => 3; }\n"));
        Assert.Equal(["csharp:ShapeTests.Sizes()"], AffectedTree.Named(before.AffectedWithout(unsized, Shapes, "csharp:Sizing").Tests));
        Assert.Equal(["csharp:ShapeTests.Asks()", "csharp:ShapeTests.Sizes()"], AffectedTree.Named(before.AffectedWithout(before.Without(Shapes), Shapes).Tests));

        // Each of two taken out reaches what the other was reached from: together, or one after the other, each with what
        // it was before it.
        var sizes = new GraphAffecting(Shapes) { Id = "csharp:Sizing.Size()" };
        var asks = new GraphAffecting("src/Asking.cs") { Id = "csharp:Asking.Size()" };
        var neither = unsized.With(("src/Asking.cs", "public static class Asking { public static int Ask(Shape shape) => shape.Area(); }\n"));
        var both = neither.AffectedSince(before, sizes, asks);
        var test = Assert.Single(both.Tests);
        var inTurn = CodebaseAffected.Of(neither.Queries, [sizes, asks], [before.Before(unsized, sizes), unsized.Before(neither, asks)]);

        Assert.Equal("csharp:ShapeTests.Sizes()", test.Id);
        Assert.Equal([sizes, asks], both.ChangesOf(test));
        Assert.Empty(both.Untested);
        Assert.Equal(["csharp:Asking.Size() taken out", "ShapeTests.Sizes tests csharp:Asking.Size()"], AffectedTree.Said(both.PathOf(test)));
        Assert.Equal([sizes, asks], inTurn.ChangesOf(Assert.Single(inTurn.Tests)));

        // The steps kept from the two taken out are the record's own: where they lead - to the type that went with the
        // member, to the test - is that of the changes to tell, no doubt of it.
        Assert.Empty(inTurn.Doubts);
    }

    /// <summary>
    /// A record of what the changes were before, made by another build of the graph - another linker's revision, other
    /// extractors, or none named - is kept as none: each change it told is `unheld`, saying which build told it, so more
    /// tests run and never fewer; one of this build is told from as it is. And a step a record keeps from a place the view
    /// still holds to a place it does not hold, which no change names, is a doubt said, never dropped in silence; from a
    /// declaration the batch took out, it is held.
    /// </summary>
    [Fact]
    public void ARecordOfAnotherBuild_IsKeptAsNone_AndAKeptStepFromAHeldPlaceToOneTheViewDoesNotHold_IsADoubtSaid()
    {
        const string Shapes = "src/Shapes.cs";
        var before = AffectedTree.Of(
            (Shapes, """
                public abstract class Shape { public virtual int Area() => 0; }
                public class Round : Shape { public override int Area() => 3; }
                public static class Sizing { public static int Size() => 1; }
                """),
            ("src/Asking.cs", "public static class Asking { public static int Ask(Shape shape) => shape.Area(); public static int Size() => Sizing.Size(); }\n"),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(null!); } [Fact] public void Sizes() { Asking.Size(); } [Fact] public void Other() { } }\n"));
        var plain = before.With((Shapes, "public abstract class Shape { public virtual int Area() => 0; }\npublic class Round : Shape { }\npublic static class Sizing { public static int Size() => 1; }\n"));
        var round = new GraphAffecting(Shapes) { Id = "csharp:Round.Area()" };
        var was = before.Before(plain, round);

        // Of this build: told from, with no doubt.
        Assert.Equal((CodeGraphLinker.Revision, GraphBefore.ThisBuild), (was.Revision, was.Extractors));
        Assert.Empty(CodebaseAffected.Of(plain.Queries, [round], [was]).Doubts);

        // Another linker's revision, other extractors, no build named: kept as none, and said.
        const string Told = "the graph holds no such declaration, and what reached it before was told by a record of another build of the graph (";
        GraphBefore[] others =
        [
            was with { Revision = CodeGraphLinker.Revision + 1 },
            was with { Extractors = ["csharp 1"] },
            was with { Revision = 0, Extractors = [] },
        ];

        Assert.Equal(
            [
                Told + $"linker's revision {CodeGraphLinker.Revision + 1}, extractors {string.Join(", ", GraphBefore.ThisBuild)}) and is not known here",
                Told + $"linker's revision {CodeGraphLinker.Revision}, extractors csharp 1) and is not known here",
                Told + "a record that names no build) and is not known here",
            ],
            others.Select(other => Assert.Single(CodebaseAffected.Of(plain.Queries, [round], [other]).Doubts).Why));

        // A caller of a declaration the view still holds is gone, and no change names it: the declaration's kept step to
        // it is a doubt said. The caller itself, taken out as the change, is held: its kept steps are its record's own.
        const string Calls = "src/Calls.cs";
        var withCallers = AffectedTree.Of(
            (Calls, "public class A { public void M() { } }\npublic class B { public void Call() { new A().M(); } }\npublic class C { public void Call() { new B().Call(); } }\n"),
            ("tests/CallTests.cs", "public class CallTests { [Fact] public void Runs() { new C().Call(); } }\n"));
        var withoutCallers = withCallers.With((Calls, "public class A { public void M() { } }\n"));
        var m = new GraphAffecting(Calls) { Id = "csharp:A.M()" };
        var lost = Assert.Single(CodebaseAffected.Of(withoutCallers.Queries, [m], [withCallers.Before(withoutCallers, m)]).Doubts);

        Assert.Equal((GraphAffectedDoubts.Unheld, Calls, m.Id), (lost.Kind, lost.Path, lost.Id));
        Assert.Equal("before, a step from it led to 'declaration csharp:B.Call()', and this view holds no such place, so what reached it by that step is not known", lost.Why);

        var b = new GraphAffecting(Calls) { Id = "csharp:B.Call()" };
        Assert.Empty(CodebaseAffected.Of(withoutCallers.Queries, [b], [withCallers.Before(withoutCallers, b)]).Doubts);
    }

    /// <summary>
    /// What the generated files a view keeps out of its links read is read against the join its link made, where the view
    /// keeps it: the first asking costs the kept-out files and what they read alone - the same for a tree of five hundred
    /// files, each reading a glob of its own, as for one of fifty (each step counted, by <c>Work.Counted</c>), of the join's
    /// sets only those the generated file reads indexed - never the tree joined again - and the join left as it was, a set
    /// the generated file alone reads the answer's own, for views over one join answer from any number of threads at once.
    /// And the view lists its kept-out files as it is indexed with no pass over its files of their own: from the view's
    /// making to the first answer, its files are looked up by path and never gone through. A view read back from the store,
    /// which keeps no join, joins the tree once for them, and answers the same.
    /// </summary>
    [Fact]
    public void WhatGeneratedCodeReads_IsReadAgainstTheLinksOwnJoin_NeverTheTreeJoinedAgain()
    {
        const string Generated = "src/Generated.cs";
        string[] read = [CodeGraphIds.FileId("docs/a.md"), CodeFileSet.Under("docs", "*.md").Id];

        static (CodebaseAffectedIndex View, long Steps, int GoneThrough) Asked(int many, bool kept)
        {
            // Each file of the code reads a folder of data of its own; the generated one reads a file and a glob of docs.
            var (view, entries, linked) = Viewed(
            [
                .. Enumerable.Range(0, many).Select(at => new CodeGraphFile($"src/F{at}.cs", "csharp", new FileExtract([]) { Paths = [new ExtractPath($"data{at}", 1) { Within = "*.json" }] })),
                .. Enumerable.Range(0, many).Select(at => new CodeGraphFile($"data{at}/a.json", "json", new FileExtract([]))),
                new(Generated, "csharp", new FileExtract([]) { Literals = [new ExtractLiteral("docs/a.md", [new ExtractLiteralPlace(1)])], Paths = [new ExtractPath("docs", 1) { Within = "*.md" }] }),
                new("docs/a.md", "markdown", new FileExtract([])),
            ], Generated, kept);
            Assert.Equal(many, linked.Join!.Joined.Sets.Count);

            var affecting = new CodebaseGraphQueries(view).Affecting;
            var steps = DssHarness.Core.Work.Counted(() => affecting.ReadInGenerated("docs/a.md").ToList());

            // The join is the view's, which any number of threads ask at once: the set the generated file alone reads is the
            // answer's own, and the join holds what it held.
            Assert.Equal(many, linked.Join!.Joined.Sets.Count);
            Assert.DoesNotContain(CodeFileSet.Under("docs", "*.md").Id, linked.Join.Joined.Sets.Keys);

            return (affecting, steps, entries.GoneThrough);
        }

        var small = Asked(50, kept: true);
        var large = Asked(500, kept: true);

        Assert.Equal(read, small.View.ReadInGenerated("docs/a.md"));
        Assert.Equal(read, large.View.ReadInGenerated("docs/a.md"));
        Assert.Equal(small.Steps, large.Steps);
        Assert.Equal((0, 0), (small.GoneThrough, large.GoneThrough));

        // A view read back from the store keeps no join: the tree is joined once for the generated files, and answers the same.
        Assert.Equal(read, Asked(50, kept: false).View.ReadInGenerated("docs/a.md"));
    }

    /// <summary>
    /// Where a view's code finds declarations as it runs is found going through each file's marks a counted step each: a
    /// file whose one mark that finds them is its last costs two steps more for each mark more before it - one in asking
    /// whether any of its marks does, one in gathering those that do - so the pass over the marks is in what the first
    /// asking counts, and a regression of it would show.
    /// </summary>
    [Fact]
    public void WhereCodeFindsDeclarations_IsFoundInAStepOfEachMark()
    {
        Assert.Equal(2L * (500 - 50), Steps(500) - Steps(50));

        static long Steps(int marks)
        {
            var extract = new FileExtract([])
            {
                Dynamic = [.. Enumerable.Range(0, marks).Select(_ => new ExtractDynamic(1, "a call through a pointer", "pointer-call")), new ExtractDynamic(1, "a type found by its name", "reflection") { Reflects = true }],
            };
            var affecting = new CodebaseGraphQueries(Viewed([new CodeGraphFile("src/R.cs", "csharp", extract)], generated: null, kept: true).Read).Affecting;

            return DssHarness.Core.Work.Counted(() => Assert.True(affecting.Finds(CodeGraphIds.FileId("src/R.cs"))));
        }
    }

    /// <summary>
    /// A call that may be any of several methods reaches each through one node standing for them (<see cref="CodeCandidateSet"/>):
    /// a change of either is followed to the test that makes the call; and where a change takes one of them away, the steps
    /// the view before it said through the set it left are kept, so the test is still reached though no view after it holds
    /// the set or the method.
    /// </summary>
    [Fact]
    public void ACallOfCandidates_IsFollowedThroughTheirSet_AndASetAChangeTakesAwayKeepsItsSteps()
    {
        const string A = "shop/a.py";
        const string B = "shop/b.py";
        string[] test = ["python:tests.test_save.test_saves"];

        var before = AffectedTree.Of(
            (A, """
                class A:
                    def save(self):
                        return 1
                """),
            (B, """
                class B:
                    def save(self):
                        return 2
                """),
            ("tests/test_save.py", """
                def test_saves(thing):
                    assert thing.save()
                """));
        var after = before.With((B, """
            class B:
                def keep(self):
                    return 2
            """));

        Assert.True(before.Queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"])));
        Assert.Equal(test, AffectedTree.Named(before.Affected(A, "python:shop.a.A.save").Tests));
        Assert.Equal(test, AffectedTree.Named(before.Affected(B, "python:shop.b.B.save").Tests));
        Assert.Equal(test, AffectedTree.Named(before.AffectedWithout(after, B, "python:shop.b.B.save").Tests));
    }

    /// <summary>
    /// A place is a set's by its own id, whether or not a view holds the set: where a change takes away one of the methods
    /// a call may be, what it reaches is named from the method on to the function that makes the call - never by the set it
    /// left, which the view after it holds no more - and a place of a set of files no view holds is of no node either.
    /// </summary>
    [Fact]
    public void ASetAChangeTookAMemberFrom_IsNoNodeOfWhatTheChangeReaches()
    {
        const string B = "shop/b.py";

        var before = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n"),
            (B, "class B:\n    def save(self):\n        return 2\n"),
            ("shop/use.py", "def go(thing):\n    return thing.save()\n"));
        var after = before.With((B, "class B:\n    def keep(self):\n        return 2\n"));
        var change = new GraphAffecting(B) { Id = "python:shop.b.B.save" };
        var affected = after.AffectedSince(before, change);

        Assert.Equal([change], affected.Untested);
        Assert.Equal(
            ["shop.use.go calls python:shop.b.B.save", "shop/b.py holds python:shop.b.B.save"],
            AffectedTree.Said(affected.ReachedBy(change)).Order(StringComparer.Ordinal));

        var gone = CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"]);
        var through = CodebaseAffectedPlaces.Key($"{CodebaseAffectedPlaces.Through}:naming", gone);
        var files = CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Content, new CodeFileSet("gone/**").Id);
        var places = new CodebaseAffectedPlaces(after.Queries, []);

        Assert.True(before.Queries.IsCandidates(gone));
        Assert.Null(after.Queries.KindOfNode(gone));
        Assert.All(new[] { through, files }, place => Assert.Null(places.NodeOf(place)));
        Assert.Equal([gone, new CodeFileSet("gone/**").Id], new[] { through, files }.Select(CodebaseAffectedPlaces.SetOf));
    }

    /// <summary>
    /// A reference bound to a set of candidates is bound to each of them: what the sites of a datum search by text for
    /// a reference of its name the graph bound to nothing (<see cref="CodebaseGraphQueries.UnboundNaming"/>) holds no file
    /// whose references of the name are bound through a set, and still the file whose reference is bound to nothing.
    /// </summary>
    [Fact]
    public void AReferenceBoundThroughASetOfCandidates_IsBound_AndOneBoundToNothingIsNot()
    {
        var tree = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n"),
            ("shop/b.py", "class B:\n    def save(self):\n        return 2\n"),
            ("shop/use.py", "def go(thing):\n    return thing.save()\n\n\ndef keep(thing):\n    return thing.save()\n"),
            ("shop/other.py", "def other():\n    return save()\n"));

        Assert.True(tree.Queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"])));
        Assert.Equal(["shop/other.py"], tree.Queries.UnboundNaming(["save"]));
    }

    /// <summary>
    /// A node a related walk reaches by an edge sure of it and through a set of candidates too is sure, and adds no text
    /// search: the steps to it are merged, the surest kept, before the walk says whether it is sure of it - so a method
    /// calling its own method and a value's of the same name is that method's sure caller, and the other method's
    /// candidate one; and its callees the one sure, the other of candidates.
    /// </summary>
    [Fact]
    public void ANodeReachedSurelyAndThroughASetOfCandidates_IsSure()
    {
        var queries = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n\n    def go(self, thing):\n        self.save()\n        return thing.save()\n"),
            ("shop/b.py", "class B:\n    def save(self):\n        return 2\n")).Queries;

        (string Id, bool Candidates, bool Doubts)[] Related(string id, string relation)
            => [.. queries.Related(id, relation, 1).Select(reached => (reached.Card.Id, reached.Candidates, queries.Doubts(reached)))];

        Assert.True(queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, ["python:shop.a.A.save", "python:shop.b.B.save"])));
        Assert.Equal([("python:shop.a.A.go", false, false)], Related("python:shop.a.A.save", GraphRelations.Callers));
        Assert.Equal([("python:shop.a.A.go", true, true)], Related("python:shop.b.B.save", GraphRelations.Callers));
        Assert.Equal([("python:shop.a.A.save", false, false), ("python:shop.b.B.save", true, true)], Related("python:shop.a.A.go", GraphRelations.Callees));

        // A card counts the caller once, however many ways reach it.
        Assert.Equal(
            [(1, 0), (1, 0), (0, 2)],
            new[] { "python:shop.a.A.save", "python:shop.b.B.save", "python:shop.a.A.go" }.Select(id => (queries.Card(id).Callers, queries.Card(id).Callees)));
    }

    /// <summary>
    /// The walk of what changes affect goes through a set of candidates once, a place of its own: from each of the m
    /// methods a call may be to the n functions that make such a call is one step each and one set between - work linear
    /// in the methods and the calls together (each step counted, by <see cref="LinearWork.Holds"/>), never the two
    /// multiplied, as an edge from each function to each method would make it.
    /// </summary>
    [Fact]
    public void TheAffectedWalk_GoesThroughASetOfCandidatesOnce_NeverFromEachMemberToEachCaller()
    {
        static (AffectedTree Tree, IReadOnlyList<IReadOnlyList<GraphStep>> Sources) Made(int many)
            => (AffectedTree.Of(
                    ("shop/calls.py", string.Concat(Enumerable.Range(0, many).Select(at => $"class C{at}:\n    def save(self):\n        return {at}\n\n\n"))),
                    ("shop/use.py", string.Concat(Enumerable.Range(0, many).Select(at => $"def go{at}(thing):\n    return thing.save()\n\n\n")))),
                [.. Enumerable.Range(0, many).Select(at => (IReadOnlyList<GraphStep>)[new GraphStep(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Declaration, $"python:shop.calls.C{at}.save"), GraphSide.In, CodeEdgeKinds.Contains, CodeConfidences.Exact)])]);

        static CodebaseAffectedWalk Walked((AffectedTree Tree, IReadOnlyList<IReadOnlyList<GraphStep>> Sources) made) => new(new CodebaseAffectedPlaces(made.Tree.Queries, []), made.Sources);

        const int Many = 20;
        var walk = Walked(Made(Many));

        Assert.Equal((1, Many), (walk.Reached.Count(CodebaseAffectedPlaces.IsThrough), walk.Reached.Count(place => CodebaseAffectedPlaces.Parsed(place).Of.StartsWith("python:shop.use.go", StringComparison.Ordinal))));

        // The set's place says the way it was come to, and no side: the way follows a call one way only.
        Assert.Equal(
            [CodebaseAffectedPlaces.Key($"{CodebaseAffectedPlaces.Through}:naming", CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, [.. Enumerable.Range(0, Many).Select(at => $"python:shop.calls.C{at}.save").Order(StringComparer.Ordinal)]))],
            walk.Reached.Where(CodebaseAffectedPlaces.IsThrough));
        LinearWork.Holds(
            many =>
            {
                var made = Made(many);
                return () => Walked(made);
            },
            Many,
            "as many methods of one name as calls of it");
    }

    /// <summary>
    /// The walk goes through a set of candidates of projects once too: from each of as many projects of one name as
    /// projects that reference that name is one step each and the set between, a place by the way it was come to - work
    /// linear in the two together (each step counted, by <see cref="LinearWork.Holds"/>), never the two multiplied, as a
    /// step from each project of the name to each that references it would make it.
    /// </summary>
    [Fact]
    public void TheAffectedWalk_GoesThroughASetOfProjectsOnce_NeverFromEachToEachThatReferencesIt()
    {
        static (CodebaseGraphQueries Queries, IReadOnlyList<IReadOnlyList<GraphStep>> Sources) Made(int many)
            => (QueriesOf(
                [
                    .. Enumerable.Range(0, many).Select(at => new CodeGraphFile($"lib{at}/lib.proj", "t", new FileExtract([new ExtractNode($"t:lib{at}", CodeNodeKinds.Project, "lib", "lib", 1, 1, "lib")]))),
                    .. Enumerable.Range(0, many).Select(at => new CodeGraphFile(
                        $"app{at}/app.proj",
                        "t",
                        new FileExtract([new ExtractNode($"t:app{at}", CodeNodeKinds.Project, $"app{at}", $"app{at}", 1, 1, $"app{at}")]) { References = [new ExtractReference($"t:app{at}", CodeEdgeKinds.ProjectReference, "lib", 1)] })),
                ]),
                [.. Enumerable.Range(0, many).Select(at => (IReadOnlyList<GraphStep>)[new GraphStep(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Project, $"t:lib{at}"), GraphSide.In, CodeEdgeKinds.Contains, CodeConfidences.Exact)])]);

        static CodebaseAffectedWalk Walked((CodebaseGraphQueries Queries, IReadOnlyList<IReadOnlyList<GraphStep>> Sources) made) => new(new CodebaseAffectedPlaces(made.Queries, []), made.Sources);

        const int Many = 20;
        var walk = Walked(Made(Many));

        Assert.Equal(
            [CodebaseAffectedPlaces.Key($"{CodebaseAffectedPlaces.Through}:building", CodeCandidateSet.IdOf(CodeEdgeKinds.ProjectReference, [.. Enumerable.Range(0, Many).Select(at => $"t:lib{at}").Order(StringComparer.Ordinal)]))],
            walk.Reached.Where(CodebaseAffectedPlaces.IsThrough));
        Assert.All(Enumerable.Range(0, Many), at => Assert.Contains(CodebaseAffectedPlaces.Key(CodebaseAffectedPlaces.Project, $"t:app{at}"), walk.Reached));
        LinearWork.Holds(
            many =>
            {
                var made = Made(many);
                return () => Walked(made);
            },
            Many,
            "as many projects of one name as projects that reference it");
    }

    /// <summary>The queries of a view of <paramref name="files"/> linked in this run, none of them generated.</summary>
    /// <param name="files">The tree's files, each with its extract.</param>
    internal static CodebaseGraphQueries QueriesOf(IReadOnlyList<CodeGraphFile> files) => new(Viewed(files, generated: null, kept: true).Read);

    /// <summary>
    /// A view of <paramref name="files"/> as a sync of this run leaves it: linked - a generated file listed and its
    /// declarations left out, its extract kept - with the link's join where <paramref name="kept"/>, as a view read back
    /// from the store has none; its entries count each time they are gone through.
    /// </summary>
    /// <param name="files">The files, each with its extract.</param>
    /// <param name="generated">The one that is generated code; none where none is.</param>
    /// <param name="kept">Whether the view keeps the join its link made.</param>
    private static (CodebaseGraphRead Read, CountedEntries Entries, CodeGraphLinked Linked) Viewed(IReadOnlyList<CodeGraphFile> files, string? generated, bool kept)
    {
        const string Blob = "0000000000000000000000000000000000000000";

        var linked = CodeGraphLinker.Link([.. files.Select(file => file.Path == generated ? file with { Extract = null } : file)]);
        var handles = CodeGraphIds.Handles(linked.Symbols.Select(symbol => symbol.Id));
        var symbols = new CodeGraphSymbolsFile(
            CodeGraphManifest.CurrentSchema,
            Blob,
            CodeGraphLinker.Revision,
            [.. linked.Symbols.Select(symbol => new CodeGraphSymbolEntry(symbol.Id, handles[symbol.Id], symbol.Kind, symbol.Paths) { Names = symbol.Names, Set = symbol.Set })],
            linked.Edges,
            linked.External)
        {
            Signs = linked.Signs,
        };
        var entries = new CountedEntries(files.ToDictionary(
            file => file.Path,
            file => new CodeGraphFileEntry(Blob, file.Path == generated ? CodeFileStates.Generated : CodeFileStates.Parsed, 1) { Language = file.Language, Lines = 1, Extract = CodeGraphIds.ExtractName(Blob, file.Path, file.Language!, 1) },
            StringComparer.Ordinal));

        return (new CodebaseGraphRead("base", "tree", null, entries, null, files.ToDictionary(file => file.Path, file => file.Extract!, StringComparer.Ordinal), () => symbols, (_, _) => null, kept ? linked.Join : null), entries, linked);
    }

    /// <summary>A view's entries that count each time they are gone through - whole, by their keys or by their values - and are looked up by path as they are.</summary>
    /// <param name="entries">The entries.</param>
    private sealed class CountedEntries(IReadOnlyDictionary<string, CodeGraphFileEntry> entries) : IReadOnlyDictionary<string, CodeGraphFileEntry>
    {
        /// <summary>How many times they were gone through.</summary>
        public int GoneThrough { get; private set; }

        /// <inheritdoc/>
        public int Count => entries.Count;

        /// <inheritdoc/>
        public IEnumerable<string> Keys
        {
            get
            {
                GoneThrough++;
                return entries.Keys;
            }
        }

        /// <inheritdoc/>
        public IEnumerable<CodeGraphFileEntry> Values
        {
            get
            {
                GoneThrough++;
                return entries.Values;
            }
        }

        /// <inheritdoc/>
        public CodeGraphFileEntry this[string key] => entries[key];

        /// <inheritdoc/>
        public bool ContainsKey(string key) => entries.ContainsKey(key);

        /// <inheritdoc/>
        public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out CodeGraphFileEntry value) => entries.TryGetValue(key, out value);

        /// <inheritdoc/>
        public IEnumerator<KeyValuePair<string, CodeGraphFileEntry>> GetEnumerator()
        {
            GoneThrough++;
            return entries.GetEnumerator();
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// What a change of what stands takes away is followed too: what an override no more answers for, what an export no
    /// more hands on, and the files an import is no more made for. What a change adds and what it leaves as it was are the
    /// view's to say, so nothing is kept of either.
    /// </summary>
    [Fact]
    public void WhatAChangeTakesAwayOfWhatStands_IsFollowedAsItWas()
    {
        const string Shapes = "src/Shapes.cs";
        const string Asking = "public static class Asking { public static int Ask(Shape shape) => shape.Area(); }\n";
        var area = new GraphAffecting(Shapes) { Id = "csharp:Round.Area()" };

        AffectedTree Shaped(string modifier) => AffectedTree.Of(
            (Shapes, $"public abstract class Shape {{ public virtual int Area() => 0; }}\npublic class Round : Shape {{ public {modifier} int Area() => 3; }}\n"),
            ("src/Asking.cs", Asking),
            ("tests/ShapeTests.cs", "public class ShapeTests { [Fact] public void Asks() { Asking.Ask(null!); } [Fact] public void Other() { } }\n"));

        var (overriding, hiding) = (Shaped("override"), Shaped("new"));

        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(hiding.AffectedSince(overriding, area).Tests));
        Assert.Equal(["csharp:ShapeTests.Asks()"], AffectedTree.Named(overriding.AffectedSince(hiding, area).Tests));
        Assert.Empty(hiding.Affected(area).Tests);

        var kept = hiding.Before(overriding, area);

        Assert.Equal([(area, true)], kept.Changes.Select(was => (was.Change, was.Held)));
        Assert.Empty(kept.Changes[0].Began);
        Assert.Empty(kept.Steps);
        Assert.Empty(kept.Doubts);
        Assert.Equal(["declaration csharp:Round.Area()", "raised csharp:Round.Area()"], overriding.Before(hiding, area).Steps.Keys.Order(StringComparer.Ordinal));

        AffectedTree Exported(string export) => AffectedTree.Of(
            ("src/cart.js", $"{export}function add() {{}}\n"),
            ("test/cart.test.js", "import { add } from '../src/cart.js';\nimport { test } from 'vitest';\ntest('adds', () => add());\ntest('other', () => {});\n"));

        Assert.Equal(
            ["javascript:test/cart.test.js.'adds'"],
            AffectedTree.Named(Exported(string.Empty).AffectedSince(Exported("export "), new GraphAffecting("src/cart.js") { Id = "javascript:src/cart.js.add" }).Tests));

        AffectedTree Using(string usings) => AffectedTree.Of(
            ("a/A.csproj", Project()),
            ("a/Usings.cs", usings),
            ("a/ATests.cs", "public class ATests { [Fact] public void A() { } }\n"),
            ("b/BTests.cs", "public class BTests { [Fact] public void B() { } }\n"));

        Assert.Equal(["csharp:ATests.A()"], AffectedTree.Named(Using("using System;\n").AffectedSince(Using("global using System.Text;\n"), new GraphAffecting("a/Usings.cs")).Tests));
    }

    /// <summary>
    /// A file taken out is followed to what read it by what is no more: the last of a folder, or of those a pattern or the
    /// beginning of an embedded name matched, and one of two that one name was of, which is now the other's alone.
    /// </summary>
    [Theory]
    [InlineData("data/last/only.json", "Lists")]
    [InlineData("data/matched/only.json", "Matches")]
    [InlineData("data/one/two.json", "Ends")]
    [InlineData("data/begins.txt", "Begins")]
    [InlineData("data/one/same.txt", "Same")]
    [InlineData("data/none.txt", "")]
    public void AFileTakenOut_IsFollowedToWhatReadItBySomethingThatIsNoMore(string path, string test)
    {
        var before = AffectedTree.Of(
            ("data/last/only.json", "{}\n"),
            ("data/matched/only.json", "{}\n"),
            ("data/one/two.json", "{}\n"),
            ("data/other/two.json", "{}\n"),
            ("data/begins.txt", "text\n"),
            ("data/one/same.txt", "text\n"),
            ("data/other/same.txt", "text\n"),
            ("data/none.txt", "text\n"),
            ("tests/Tests.csproj", Project("""
                <EmbeddedResource Include="../data/begins.txt" LogicalName="Texts.begins" />
                <EmbeddedResource Include="../data/one/same.txt" LogicalName="the-same" />
                <EmbeddedResource Include="../data/other/same.txt" LogicalName="the-same" />
                """)),
            ("tests/ReadTests.cs", """
                using System.IO;

                public class ReadTests
                {
                    [Fact] public void Lists() { Directory.GetFiles("data/last"); }
                    [Fact] public void Matches() { Directory.GetFiles("data/matched", "*.json"); }
                    [Fact] public void Ends() { Find.Text("two.json"); }
                    [Fact] public void Begins() { Find.Embedded("Texts." + Find.Name); }
                    [Fact] public void Same() { Find.Embedded("the-same"); }
                    [Fact] public void Other() { }
                }
                """));

        Assert.Equal(Tests("ReadTests", test), AffectedTree.Named(before.AffectedWithout(before.Without(path), path).Tests));
    }

    /// <summary>A part of a type that another file holds the rest of is taken out with what it alone declared, and the type is still what it was part of.</summary>
    [Fact]
    public void APartTakenOut_IsOfItsType()
    {
        var before = AffectedTree.Of(
            (Cart, "public partial class Cart { public void Add() { } }\n"),
            ("src/Cart.More.cs", "public partial class Cart { public void Save() { } public static void Clear() { } }\n"),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } [Fact] public void Clears() { Cart.Clear(); } [Fact] public void Other() { } }\n"));

        var after = before.Without("src/Cart.More.cs");

        Assert.Equal(["csharp:CartTests.Adds()", "csharp:CartTests.Clears()"], AffectedTree.Named(before.AffectedWithout(after, "src/Cart.More.cs").Tests));

        var taken = before.Before(after, new GraphAffecting("src/Cart.More.cs")).Steps;

        // What it declared, which the type holds no more; and of the type's own steps none but those.
        Assert.Contains("declaration csharp:Cart.Clear()", taken.Keys);
        Assert.Equal(["declaration csharp:Cart.Clear()", "declaration csharp:Cart.Save()"], taken["whole csharp:Cart"].Select(step => step.To).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(taken.Keys, place => place.EndsWith("Cart.Add()", StringComparison.Ordinal) || place == "type csharp:Cart");
    }

    /// <summary>What a file's change is told of is what the file declares, and nothing else of a namespace it declares a part of.</summary>
    [Fact]
    public void WhatAFileWas_IsNoneOfTheRestOfItsNamespace()
    {
        var before = AffectedTree.Of(
            ("src/a.cs", "namespace Shop;\n\npublic class A { public void Goes() => B.Go(); }\n"),
            ("src/b.cs", "namespace Shop;\n\npublic class B { public static void Go() { } }\n"));

        var after = before.Without("src/a.cs");
        var taken = before.Before(after, new GraphAffecting("src/a.cs")).Steps;

        Assert.Contains("whole csharp:Shop.A", taken.Keys);
        Assert.DoesNotContain(taken.Keys, place => place.Contains("Shop.B", StringComparison.Ordinal));

        // Nothing calls it any more, so it has a step less, which its own change is told of.
        Assert.Contains("declaration csharp:Shop.B.Go()", before.Before(after, new GraphAffecting("src/b.cs")).Steps.Keys);
    }

    /// <summary>What was there before is kept in a record, and read back as it was: with no test as one is run, which is the view's it was told by.</summary>
    [Fact]
    public void WhatWasBefore_ReadsBackAsItWasWritten()
    {
        var tree = AffectedTree.Of(
            (Cart, "public class Cart : IDisposable { public void Add() { } public void Dispose() { } }\n"),
            ("src/Shop.csproj", Project()),
            ("tests/CartTests.cs", "public class CartTests { [Fact] public void Adds() { var cart = new Cart(); cart.Add(); } }\n"));

        var cart = new GraphAffecting(Cart);
        var after = tree.Without(Cart);
        var before = tree.Before(after, cart);
        var read = JsonSerializer.Deserialize<GraphBefore>(JsonSerializer.Serialize(before, JsonStateFile.Options), JsonStateFile.Options)!;
        var (was, same) = (Assert.Single(before.Changes), Assert.Single(read.Changes));

        Assert.Equal((cart, true), (same.Change, same.Held));
        Assert.Equal([$"loaded file:{Cart}"], was.Began.Select(step => step.To));
        Assert.Equal(was.Began, same.Began);
        Assert.Equal(before.Steps.Keys, read.Steps.Keys);
        Assert.All(before.Steps, from => Assert.Equal(from.Value, read.Steps[from.Key]));
        Assert.Equal(
            ["declaration csharp:Cart.Add()", "declaration csharp:Cart.Dispose()"],
            before.Steps.Keys.Where(place => place.StartsWith("declaration", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:CartTests.Adds()"], AffectedTree.Named(CodebaseAffected.Of(after.Queries, [cart], [read]).Tests));

        var hosted = AffectedTree.Of((Cart, "public class Cart : BackgroundService { }\n"));
        var doubted = hosted.Before(hosted.Without(Cart), cart);
        var doubts = JsonSerializer.Deserialize<GraphBefore>(JsonSerializer.Serialize(doubted, JsonStateFile.Options), JsonStateFile.Options)!.Doubts;

        Assert.Equal(["type csharp:Cart"], doubts.Keys);
        Assert.Equal((GraphAffectedDoubts.Unlinked, Cart, "csharp:Cart"), (doubts["type csharp:Cart"].Kind, doubts["type csharp:Cart"].Path, doubts["type csharp:Cart"].Id));

        var tests = tree.Before(tree.Without("tests/CartTests.cs"), new GraphAffecting("tests/CartTests.cs")).Steps.Values.SelectMany(steps => steps).Select(step => step.To).ToList();

        Assert.Contains("runs csharp:CartTests", tests);
        Assert.DoesNotContain(tests, place => place.StartsWith("run ", StringComparison.Ordinal));
    }

    // ---- What is told of it ----

    /// <summary>
    /// Each test is told with every change that reaches it and its best path - from the change, by each node once, each as
    /// it stands to the one before - and the tests a change is tested by directly come first. A change that reaches none
    /// is told with all it did reach, the nearest first, and one that reaches nothing with nothing.
    /// </summary>
    [Fact]
    public void EachTest_IsToldWithItsChangesAndItsPath_AndAChangeThatReachesNone_WithWhatItDid()
    {
        var tree = AffectedTree.Of(
            (Cart, """
                namespace Shop;

                public class Cart
                {
                    public void Add() { Check(); }
                    public static void Check() { }
                    public static void Print() { }
                    public static void Report() { Print(); }
                    public static void Alone() { }
                }
                """),
            ("docs/cart.md", "# Cart\n"),
            ("data/none.txt", "text\n"),
            ("tests/CartTests.cs", """
                using Shop;

                public class CartTests
                {
                    private readonly string _text = System.IO.File.ReadAllText("docs/cart.md");
                    [Fact] public void Adds() { new Cart().Add(); }
                    [Fact] public void Checks() { Cart.Check(); }
                }
                """));

        var check = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Check()" };
        var add = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Add()" };
        var print = new GraphAffecting(Cart) { Id = "csharp:Shop.Cart.Print()" };
        var none = new GraphAffecting("data/none.txt");
        var document = new GraphAffecting("docs/cart.md");
        var affected = tree.Affected(check, add, print, none, document);

        Assert.Equal([check, add, print, none, document], affected.Changes);
        Assert.Equal(["csharp:CartTests.Adds()", "csharp:CartTests.Checks()"], AffectedTree.Named(affected.Tests));
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.DoubtTests);
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Programs);
        Assert.Equal([print, none], affected.Untested);

        var adds = affected.Tests.Single(test => test.Id == "csharp:CartTests.Adds()");
        var checks = affected.Tests.Single(test => test.Id == "csharp:CartTests.Checks()");

        Assert.Equal([check, add, document], affected.ChangesOf(adds));
        Assert.Equal([check, document], affected.ChangesOf(checks));
        Assert.Empty(affected.DoubtsOf(adds));
        Assert.Equal(["Shop.Cart.Check changed", "CartTests.Checks tests Shop.Cart.Check"], AffectedTree.Said(affected.PathOf(checks)));

        // A path goes by each node once, however many places of it the walk went through.
        var read = tree.Affected("docs/cart.md");
        Assert.Equal(
            ["docs/cart.md changed", "CartTests._text reads docs/cart.md", "CartTests holds CartTests._text", "CartTests.Adds is run by CartTests"],
            AffectedTree.Said(read.PathOf(read.Tests.Single(test => test.Id == "csharp:CartTests.Adds()"))));

        Assert.Equal(["Shop.Cart.Report calls Shop.Cart.Print", "src/Cart.cs holds Shop.Cart.Print"], AffectedTree.Said(affected.ReachedBy(print)).Order(StringComparer.Ordinal));
        Assert.Empty(affected.ReachedBy(none));

        // Only what was asked of, and what was answered, is told of.
        Assert.Throws<ArgumentOutOfRangeException>("change", () => affected.ReachedBy(new GraphAffecting("other")));
        Assert.Throws<ArgumentOutOfRangeException>("test", () => affected.PathOf(adds with { Id = "other" }));
        Assert.Throws<ArgumentOutOfRangeException>("doubt", () => affected.PathOf(new GraphAffectedDoubt(GraphAffectedDoubts.Unheld, "other", "why")));

        // A declaration reached that no program begins at is no program, and an id nothing reached is none either.
        Assert.Throws<ArgumentOutOfRangeException>("program", () => affected.PathOf("csharp:Shop.Cart.Add()"));
        Assert.Throws<ArgumentOutOfRangeException>("program", () => affected.PathOf("other"));
    }

    /// <summary>No change is no test and no doubt.</summary>
    [Fact]
    public void NoChange_AffectsNothing()
    {
        var affected = AffectedTree.Of(("tests/ATests.cs", "public class ATests { [Fact] public void A() { } }\n")).Affected();

        Assert.Empty(affected.Changes);
        Assert.Empty(affected.Tests);
        Assert.Empty(affected.Doubts);
        Assert.Empty(affected.Unbounded);
        Assert.Empty(affected.Untested);
    }

    /// <summary>A program whose beginning is reached is told by that, since a build may run it as a test under a name no source says; one that is not reached is not.</summary>
    [Fact]
    public void AProgramThatIsReached_IsTold()
    {
        var tree = AffectedTree.Of(
            ("src/size.hpp", "int size();\n"),
            ("src/size.cpp", "#include \"size.hpp\"\nint size() { return 1; }\n"),
            ("tests/size_main.cpp", "#include \"../src/size.hpp\"\nint check() { return size(); }\nint main() { return check(); }\n"),
            ("tests/other_main.cpp", "int main() { return 0; }\n"));

        var affected = tree.Affected("src/size.cpp", "cpp:size()");
        var program = Assert.Single(affected.Programs);

        Assert.Equal("cpp:tests/size_main.cpp:main()", program);
        Assert.Equal(["size changed", "check calls size", "main calls check"], AffectedTree.Said(affected.PathOf(program)));
    }

    /// <summary>
    /// A program's own beginning that runs a test framework's tests runs every test it is built with, as the framework's
    /// own main would: a change that reaches only it reaches them. One that runs none of them reaches none.
    /// </summary>
    [Fact]
    public void AMainThatRunsATestFramework_ReachesTheTestsItRuns()
    {
        var tree = AffectedTree.Of(
            ("tests/cart_test.cpp", "#include <gtest/gtest.h>\nTEST(Cart, Adds) { }\n"),
            ("tests/main.cpp", "#include <gtest/gtest.h>\nint main(int argc, char** argv)\n{\n    testing::InitGoogleTest(&argc, argv);\n    return RUN_ALL_TESTS();\n}\n"),
            ("tools/main.cpp", "int main(int argc, char** argv) { return argc; }\n"));

        Assert.Equal(["cpp:tests/cart_test.cpp:Cart.Adds"], AffectedTree.Named(tree.Affected("tests/main.cpp", "cpp:tests/main.cpp:main(int,char**)").Tests));
        Assert.Empty(tree.Affected("tools/main.cpp", "cpp:tools/main.cpp:main(int,char**)").Tests);
    }

    /// <summary>
    /// What a runner's configuration has the runner load before every test - a set-up file, one joined to the configuration's
    /// own directory and named as a module, with no extension, whatever root the runner names the rest from, a global set-up, Mocha's first
    /// file, a test environment, a transformer's options however deep its value holds them - is a change of
    /// its project, as package.json's own sections' are: a change of one reaches every test the project runs, whether the
    /// configuration is code, JSON or YAML - a YAML alias read as the value its anchor names. One the configuration names by
    /// a value the reader does not read may be any file below the project's folder, so a change of any of them is in doubt
    /// for the project's tests.
    /// </summary>
    [Fact]
    public void WhatARunnersConfigurationLoads_IsAChangeOfItsProject()
    {
        var tree = AffectedTree.Of(
            ("web/package.json", "{ \"name\": \"web\" }\n"),
            ("web/jest.config.js", "module.exports = {\n  rootDir: 'test',\n  setupFiles: ['<rootDir>/setup.js', 'jest-canvas-mock'],\n  setupFilesAfterEnv: [path.join(__dirname, 'test/after')],\n  globalSetup: require.resolve('./test/global.js'),\n  testEnvironment: '<rootDir>/env.js',\n  transform: { js: ['babel-jest', { configFile: './babel.js', cache: false, workers: 2 }] },\n};\n"),
            ("web/test/setup.js", "global.ready = true;\n"),
            ("web/test/after.js", "global.after = true;\n"),
            ("web/test/global.js", "module.exports = async () => {};\n"),
            ("web/test/env.js", "module.exports = class Env {};\n"),
            ("web/test/babel.js", "module.exports = {};\n"),
            ("web/test/cart.test.js", "test('adds', () => {});\n"),
            ("api/package.json", "{ \"name\": \"api\" }\n"),
            ("api/.mocharc.json", "{ \"require\": [\"ts-node/register\", \"./test/setup.js\"], \"file\": \"./test/first.js\" }\n"),
            ("api/test/setup.js", "global.ready = true;\n"),
            ("api/test/first.js", "global.first = true;\n"),
            ("api/test/order.spec.js", "it('ships', () => {});\n"),
            ("jobs/package.json", "{ \"name\": \"jobs\" }\n"),
            ("jobs/.mocharc.yml", "x-hooks: &hooks ./test/hooks.js\nrequire:\n  - *hooks\n  - ./test/more.js\n"),
            ("jobs/test/hooks.js", "global.ready = true;\n"),
            ("jobs/test/more.js", "global.more = true;\n"),
            ("jobs/test/run.spec.js", "it('runs', () => {});\n"));

        (string Setup, string Test)[] loaded =
        [
            ("web/test/setup.js", "web/test/cart.test.js"), ("web/test/after.js", "web/test/cart.test.js"), ("web/test/global.js", "web/test/cart.test.js"),
            ("web/test/env.js", "web/test/cart.test.js"), ("web/test/babel.js", "web/test/cart.test.js"),
            ("api/test/setup.js", "api/test/order.spec.js"), ("api/test/first.js", "api/test/order.spec.js"),
            ("jobs/test/hooks.js", "jobs/test/run.spec.js"), ("jobs/test/more.js", "jobs/test/run.spec.js"),
        ];

        foreach (var (setup, test) in loaded)
        {
            var affected = tree.Affected(setup);

            Assert.Equal([test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // Named by a value the reader does not read: any file below the project's folder may be what it loads.
        var computed = tree.With(("web/jest.config.js", "const setups = ['./test/setup.js'];\nmodule.exports = { setupFiles: setups };\n"));
        var doubted = computed.Affected("web/test/after.js");
        var doubt = Assert.Single(doubted.Doubts);

        Assert.Equal((GraphAffectedDoubts.Unlinked, "web/jest.config.js", "npm:web/package.json"), (doubt.Kind, doubt.Path, Assert.Single(doubt.Projects)));
        Assert.Equal(["web/test/cart.test.js"], doubted.DoubtTests.Select(one => one.Path));
        Assert.Empty(computed.Affected("api/test/setup.js").Doubts);

        // So may what an alias whose anchor the file does not hold stands for - as what it loads, or merged anywhere in the
        // file - and what follows the place a file stops reading at, in YAML as in JSON.
        (string Path, string Text, string Changed, string Test)[] unread =
        [
            ("jobs/.mocharc.yml", "require:\n  - *hooks\n  - ./test/more.js\n", "jobs/test/hooks.js", "jobs/test/run.spec.js"),
            ("jobs/.mocharc.yml", "<<: *defaults\nrequire: ./test/more.js\n", "jobs/test/hooks.js", "jobs/test/run.spec.js"),
            ("jobs/.mocharc.yml", "require: ./test/more.js\nfile: @{{ hooks }}\n", "jobs/test/hooks.js", "jobs/test/run.spec.js"),
            ("api/.mocharc.json", "{ \"require\": [\"./test/setup.js\" }\n", "api/test/first.js", "api/test/order.spec.js"),
        ];

        foreach (var (path, text, changed, test) in unread)
        {
            var reached = tree.With((path, text)).Affected(changed);
            var wide = Assert.Single(reached.Doubts);

            Assert.Equal((GraphAffectedDoubts.Unlinked, path), (wide.Kind, wide.Path));
            Assert.Equal([test], reached.DoubtTests.Select(one => one.Path));
        }
    }

    /// <summary>
    /// What a runner's configuration has it load is named from the root its runner reads there: Vitest's and Vite's root,
    /// test.root before it, a workspace's project's own, a path joined to __dirname among them; Jest's rootDir, of the
    /// configuration or the project that gives it alone - a project that gives none named from the configuration's
    /// directory, and a &lt;rootDir&gt; a project's begins with that directory, in code, JSON and a package's jest section alike.
    /// An object that spreads another in, which may bring a root, and one no other holds in a file that gives a root, which
    /// may place it under one by a name, are named from every root the file gives and its directory. A Vitest configuration
    /// that merges a Vite one in - by mergeConfig or a spread, bound by an import of it - names its loads from that one's root
    /// first, and from every root besides where the Vite one comes after a root of its own. A root given a value the reader
    /// does not read - a property of its name written alone among them, a Vite configuration's another merges in - or a path
    /// from the root of a disk, is a doubt of the project's tests, never the file's directory taken for it; and so is a
    /// configuration merged in whose root the reader cannot tell - a package's, a file's no runner reads as a configuration, a
    /// call's - and one a Vite configuration merges in from another file under no root of its own.
    /// </summary>
    [Fact]
    public void WhatARunnersConfigurationLoads_IsNamedFromTheRootItsRunnerReads()
    {
        var tree = AffectedTree.Of(
            ("web/package.json", "{ \"name\": \"web\" }\n"),
            ("web/vitest.config.ts", "export default { root: 'src', test: { setupFiles: ['./setup.ts'] } };\n"),
            ("web/setup.ts", "export {};\n"),
            ("web/src/setup.ts", "export {};\n"),
            ("web/src/cart.test.ts", "import { test } from 'vitest';\ntest('adds', () => {});\n"),
            ("app/package.json", "{ \"name\": \"app\" }\n"),
            ("app/vite.config.ts", "import path from 'node:path';\nexport default defineConfig({\n  root: 'client',\n  test: { root: path.resolve(__dirname, 'spec'), globalSetup: './global.ts' },\n});\n"),
            ("app/client/global.ts", "export default () => {};\n"),
            ("app/spec/global.ts", "export default () => {};\n"),
            ("app/spec/page.test.ts", "import { test } from 'vitest';\ntest('shows', () => {});\n"),
            ("lib/package.json", "{ \"name\": \"lib\" }\n"),
            ("lib/jest.config.js", "module.exports = {\n  rootDir: 'src',\n  setupFiles: ['<rootDir>/own.js'],\n  projects: [{ setupFiles: ['<rootDir>/setup.js'] }],\n};\n"),
            ("lib/setup.js", "global.ready = true;\n"),
            ("lib/own.js", "global.own = true;\n"),
            ("lib/src/own.js", "global.own = true;\n"),
            ("lib/src/setup.js", "global.ready = true;\n"),
            ("lib/test/sum.test.js", "test('sums', () => {});\n"),
            ("kit/package.json", "{ \"name\": \"kit\" }\n"),
            ("kit/vitest.config.ts", "const base = { root: 'src' };\nexport default { ...base, test: { setupFiles: ['./setup.ts'] } };\n"),
            ("kit/setup.ts", "export {};\n"),
            ("kit/src/setup.ts", "export {};\n"),
            ("kit/src/kit.test.ts", "import { test } from 'vitest';\ntest('kits', () => {});\n"),
            ("ws/package.json", "{ \"name\": \"ws\" }\n"),
            ("ws/vitest.workspace.json", "[\n  { \"root\": \"pkg\", \"test\": { \"setupFiles\": [\"./setup.ts\"] } }\n]\n"),
            ("ws/setup.ts", "export {};\n"),
            ("ws/pkg/setup.ts", "export {};\n"),
            ("ws/pkg/one.test.ts", "import { test } from 'vitest';\ntest('one', () => {});\n"),
            ("pk/package.json", "{ \"name\": \"pk\", \"jest\": { \"rootDir\": \"src\", \"projects\": [{ \"rootDir\": \"other\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] } }\n"),
            ("pk/other/setup.js", "global.ready = true;\n"),
            ("pk/src/setup.js", "global.ready = true;\n"),
            ("pk/test/pk.test.js", "test('packs', () => {});\n"),
            ("rd/package.json", "{ \"name\": \"rd\" }\n"),
            ("rd/jest.config.js", "module.exports = {\n  projects: [{ displayName: 'client', rootDir: '<rootDir>/client', setupFiles: ['<rootDir>/setup.js'] }],\n};\n"),
            ("rd/setup.js", "global.ready = true;\n"),
            ("rd/client/setup.js", "global.ready = true;\n"),
            ("rd/test/rd.test.js", "test('roots', () => {});\n"),
            ("rj/package.json", "{ \"name\": \"rj\" }\n"),
            ("rj/jest.config.json", "{ \"projects\": [{ \"rootDir\": \"<rootDir>/client\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] }\n"),
            ("rj/setup.js", "global.ready = true;\n"),
            ("rj/client/setup.js", "global.ready = true;\n"),
            ("rj/test/rj.test.js", "test('reads', () => {});\n"),
            ("rp/package.json", "{ \"name\": \"rp\", \"jest\": { \"projects\": [{ \"rootDir\": \"<rootDir>/client\", \"setupFiles\": [\"<rootDir>/setup.js\"] }] } }\n"),
            ("rp/setup.js", "global.ready = true;\n"),
            ("rp/client/setup.js", "global.ready = true;\n"),
            ("rp/test/rp.test.js", "test('sections', () => {});\n"),
            ("vp/package.json", "{ \"name\": \"vp\" }\n"),
            ("vp/vitest.config.ts", "const test = { setupFiles: ['./setup.ts'] };\nexport default { root: 'src', test };\n"),
            ("vp/setup.ts", "export {};\n"),
            ("vp/src/setup.ts", "export {};\n"),
            ("vp/src/vp.test.ts", "import { test } from 'vitest';\ntest('placed', () => {});\n"),
            ("mv/package.json", "{ \"name\": \"mv\" }\n"),
            ("mv/vite.config.ts", "export default { root: 'src' };\n"),
            ("mv/vitest.config.ts", "import viteConfig from './vite.config';\nexport default mergeConfig(viteConfig, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n"),
            ("mv/base.ts", "export default {};\n"),
            ("mv/setup.ts", "export {};\n"),
            ("mv/lib/setup.ts", "export {};\n"),
            ("mv/src/setup.ts", "export {};\n"),
            ("mv/src/mv.test.ts", "import { test } from 'vitest';\ntest('merges', () => {});\n"),
            ("ms/package.json", "{ \"name\": \"ms\" }\n"),
            ("ms/vite.config.ts", "export default { root: 'src' };\n"),
            ("ms/vitest.config.ts", "import viteConfig from './vite.config';\nexport default { ...viteConfig, define: { ...process.env }, test: { exclude: ['e2e', ...configDefaults.exclude], setupFiles: ['./setup.ts'] } };\n"),
            ("ms/setup.ts", "export {};\n"),
            ("ms/src/setup.ts", "export {};\n"),
            ("ms/src/ms.test.ts", "import { test } from 'vitest';\ntest('spreads', () => {});\n"));

        (string Changed, string? Test)[] reached =
        [
            ("web/src/setup.ts", "web/src/cart.test.ts"), ("web/setup.ts", null),
            ("app/spec/global.ts", "app/spec/page.test.ts"), ("app/client/global.ts", null),
            ("lib/src/own.js", "lib/test/sum.test.js"), ("lib/own.js", null), ("lib/setup.js", "lib/test/sum.test.js"), ("lib/src/setup.js", null),
            ("kit/setup.ts", "kit/src/kit.test.ts"), ("kit/src/setup.ts", "kit/src/kit.test.ts"),
            ("ws/pkg/setup.ts", "ws/pkg/one.test.ts"), ("ws/setup.ts", null),
            ("pk/other/setup.js", "pk/test/pk.test.js"), ("pk/src/setup.js", null),
            ("rd/client/setup.js", "rd/test/rd.test.js"), ("rd/setup.js", null),
            ("rj/client/setup.js", "rj/test/rj.test.js"), ("rj/setup.js", null),
            ("rp/client/setup.js", "rp/test/rp.test.js"), ("rp/setup.js", null),
            ("vp/src/setup.ts", "vp/src/vp.test.ts"), ("vp/setup.ts", "vp/src/vp.test.ts"),
            ("mv/src/setup.ts", "mv/src/mv.test.ts"), ("mv/setup.ts", null), ("mv/lib/setup.ts", null),
            ("ms/src/setup.ts", "ms/src/ms.test.ts"), ("ms/setup.ts", null),
        ];

        foreach (var (changed, test) in reached)
        {
            var affected = tree.Affected(changed);

            Assert.Equal(test is null ? [] : [test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A Vite configuration merged in after a root of the file's own may give the root over it: both are read.
        var after = tree.With(("mv/vitest.config.ts", "import viteConfig from './vite.config';\nexport default mergeConfig(defineConfig({ root: 'lib', test: { setupFiles: ['./setup.ts'] } }), viteConfig);\n"));

        foreach (var (changed, test) in (ReadOnlySpan<(string, string?)>)[("mv/src/setup.ts", "mv/src/mv.test.ts"), ("mv/lib/setup.ts", "mv/src/mv.test.ts")])
        {
            var affected = after.Affected(changed);

            Assert.Equal(test is null ? [] : [test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Doubts);
        }

        // A root the reader cannot tell - a value it does not read, a path from the root of a disk, a jest section's that is no
        // string, a property of its name written alone, a Vite configuration's - is a doubt of the project's tests, in code,
        // JSON and a package's manifest alike; and so is a configuration merged in whose root it cannot tell - a package's, a
        // file's no runner reads as a configuration, a call's - and one a Vite configuration merges in under no root of its own.
        (string Path, string Text, string Changed, string Test)[] untold =
        [
            ("web/vitest.config.ts", "export default { root: process.env.ROOT, test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts", "web/src/cart.test.ts"),
            ("web/vitest.config.ts", "export default { root: '/srv/web', test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts", "web/src/cart.test.ts"),
            ("web/vitest.config.ts", "const root = 'src';\nexport default { root, test: { setupFiles: ['./setup.ts'] } };\n", "web/src/setup.ts", "web/src/cart.test.ts"),
            ("web/vite.config.ts", "export default { root: process.env.ROOT };\n", "web/setup.ts", "web/src/cart.test.ts"),
            ("mv/vitest.config.ts", "import base from '@acme/vitest-config';\nexport default mergeConfig(base, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("mv/vitest.config.ts", "import base from './base';\nexport default mergeConfig(base, defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("mv/vitest.config.ts", "export default mergeConfig(makeBase(), defineConfig({ test: { setupFiles: ['./setup.ts'] } }));\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("mv/vite.config.ts", "import shared from '../ms/vite.config';\nexport default mergeConfig(shared, { plugins: [] });\n", "mv/src/setup.ts", "mv/src/mv.test.ts"),
            ("ws/vitest.workspace.json", "[\n  { \"root\": 2, \"test\": { \"setupFiles\": [\"./setup.ts\"] } }\n]\n", "ws/pkg/setup.ts", "ws/pkg/one.test.ts"),
            ("pk/package.json", "{ \"name\": \"pk\", \"jest\": { \"rootDir\": [\"src\"], \"setupFiles\": [\"<rootDir>/setup.js\"] } }\n", "pk/src/setup.js", "pk/test/pk.test.js"),
        ];

        foreach (var (path, text, changed, test) in untold)
        {
            var doubted = tree.With((path, text)).Affected(changed);
            var doubt = Assert.Single(doubted.Doubts);

            Assert.Equal((GraphAffectedDoubts.Unlinked, path), (doubt.Kind, doubt.Path));
            Assert.Equal([test], doubted.DoubtTests.Select(one => one.Path));
        }
    }

    /// <summary>
    /// What pytest's options have it load before any test - a plugin <c>-p</c> names, pytest-django's settings module - is a
    /// change of the project whose configuration names it, found as Python finds a module, from the configuration's directory
    /// or under a root of its layout, whether a pyproject.toml - its native <c>[tool.pytest]</c> too - a setup.cfg, or pytest's
    /// own pytest.ini, tox.ini or pytest.toml says it; one <c>-p no:</c> turns off names none.
    /// </summary>
    [Fact]
    public void WhatPytestsOptionsLoad_IsAChangeOfItsProject()
    {
        var tree = AffectedTree.Of(
            ("shop/pyproject.toml", "[project]\nname = \"shop\"\n\n[tool.pytest.ini_options]\naddopts = \"-p tests.plugin -p no:cacheprovider\"\nDJANGO_SETTINGS_MODULE = \"shop.settings\"\npythonpath = [\"src\"]\n"),
            ("shop/tests/plugin.py", "READY = True\n"),
            ("shop/src/shop/__init__.py", ""),
            ("shop/src/shop/settings.py", "DEBUG = True\n"),
            ("shop/tests/test_cart.py", "def test_adds():\n    assert True\n"),
            ("jobs/setup.cfg", "[metadata]\nname = jobs\n\n[tool:pytest]\naddopts =\n    -pfixtures.hooks\n"),
            ("jobs/fixtures/hooks/__init__.py", "READY = True\n"),
            ("jobs/tests/test_run.py", "def test_runs():\n    assert True\n"),
            ("jobs/tox.ini", "[tox]\nenvlist = py3\n\n[pytest]\naddopts = -p fixtures.extra\n"),
            ("jobs/fixtures/extra.py", "EXTRA = True\n"),
            ("api/pyproject.toml", "[project]\nname = \"api\"\n"),
            ("api/pytest.ini", "[pytest]\naddopts = -p api_hooks\npythonpath = support\n"),
            ("api/support/api_hooks.py", "READY = True\n"),
            ("api/support/util.py", "def helper():\n    return 1\n"),
            ("api/tests/test_api.py", "import util\n\ndef test_api():\n    assert util.helper()\n"),
            ("lab/pyproject.toml", "[project]\nname = \"lab\"\n\n[tool.pytest]\naddopts = [\"-p\", \"lab_plugin\"]\n"),
            ("lab/lab_plugin.py", "READY = True\n"),
            ("lab/tests/test_lab.py", "def test_lab():\n    assert True\n"),
            ("tools/pyproject.toml", "[project]\nname = \"tools\"\n"),
            ("tools/pytest.toml", "[pytest]\nDJANGO_SETTINGS_MODULE = \"conf.settings\"\n"),
            ("tools/conf/settings.py", "DEBUG = True\n"),
            ("tools/tests/test_tools.py", "def test_tools():\n    assert True\n"));

        // pytest's own configuration - pytest.ini, tox.ini, pytest.toml - is read as a project file is, and reaches the
        // project that looks for it; a pytest.ini's pythonpath is a root a test's bare import is looked for under.
        (string Loaded, string Test)[] loaded =
        [
            ("shop/tests/plugin.py", "shop/tests/test_cart.py"), ("shop/src/shop/settings.py", "shop/tests/test_cart.py"), ("jobs/fixtures/hooks/__init__.py", "jobs/tests/test_run.py"),
            ("jobs/fixtures/extra.py", "jobs/tests/test_run.py"), ("api/support/api_hooks.py", "api/tests/test_api.py"), ("api/support/util.py", "api/tests/test_api.py"),
            ("lab/lab_plugin.py", "lab/tests/test_lab.py"), ("tools/conf/settings.py", "tools/tests/test_tools.py"),
        ];

        foreach (var (file, test) in loaded)
        {
            Assert.Equal([test], tree.Affected(file).Tests.Select(one => one.Path));
        }
    }

    /// <summary>
    /// pytest's own configuration is given to every test below its directory, the root pytest runs them from, whether a
    /// project holds it or none does: a change of it, of a module its options load or of a conftest.py there is a change of
    /// each of those tests, and of no test outside it - a pytest.ini below a project's folder, which the project does not
    /// look for, among them. A testpaths entry outside the directory collects tests the file's place does not tell, so a change
    /// of what the file loads is in doubt for the tests below that entry: those of the projects of the tests there, and every
    /// test where those cannot be told - a test there built with no project.
    /// </summary>
    [Fact]
    public void APytestConfigurationWithNoProject_IsAChangeOfTheTestsBelowIt()
    {
        var tree = AffectedTree.Of(
            ("ci/pytest.ini", "[pytest]\naddopts = -p ci_hooks\n"),
            ("ci/ci_hooks.py", "READY = True\n"),
            ("ci/conftest.py", "def helper():\n    return 1\n"),
            ("ci/tests/test_ci.py", "def test_ci():\n    assert True\n"),
            ("web/tox.ini", "[tox]\nenvlist = py3\n\n[pytest]\nDJANGO_SETTINGS_MODULE = site.settings\n"),
            ("web/site/__init__.py", ""),
            ("web/site/settings.py", "DEBUG = True\n"),
            ("web/tests/test_web.py", "def test_web():\n    assert True\n"),
            ("lib/pyproject.toml", "[project]\nname = \"lib\"\n"),
            ("lib/pkg/pytest.toml", "[pytest]\naddopts = [\"-p\", \"pkg_hooks\"]\n"),
            ("lib/pkg/pkg_hooks.py", "READY = True\n"),
            ("lib/pkg/tests/test_pkg.py", "def test_pkg():\n    assert True\n"),
            ("lib/tests/test_lib.py", "def test_lib():\n    assert True\n"),
            ("other/tests/test_other.py", "def test_other():\n    assert True\n"));

        (string Changed, string Test)[] reached =
        [
            ("ci/pytest.ini", "ci/tests/test_ci.py"), ("ci/ci_hooks.py", "ci/tests/test_ci.py"), ("ci/conftest.py", "ci/tests/test_ci.py"),
            ("web/tox.ini", "web/tests/test_web.py"), ("web/site/settings.py", "web/tests/test_web.py"),
            ("lib/pkg/pytest.toml", "lib/pkg/tests/test_pkg.py"), ("lib/pkg/pkg_hooks.py", "lib/pkg/tests/test_pkg.py"),
        ];

        foreach (var (changed, test) in reached)
        {
            var affected = tree.Affected(changed);

            Assert.Equal([test], affected.Tests.Select(one => one.Path));
            Assert.Empty(affected.Unbounded);
        }

        var outside = AffectedTree.Of(
            ("e2e/pytest.ini", "[pytest]\ntestpaths = tests ../suites\naddopts = -p e2e_hooks\n"),
            ("e2e/e2e_hooks.py", "READY = True\n"),
            ("e2e/tests/test_e2e.py", "def test_e2e():\n    assert True\n"),
            ("suites/test_flow.py", "def test_flow():\n    assert True\n"));
        var doubted = outside.Affected("e2e/e2e_hooks.py");
        var doubt = Assert.Single(doubted.Doubts);

        Assert.Equal(["e2e/tests/test_e2e.py"], doubted.Tests.Select(one => one.Path));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "e2e/pytest.ini"), (doubt.Kind, doubt.Path));
        Assert.Equal([doubt], doubted.Unbounded);
        Assert.Empty(outside.With(("e2e/pytest.ini", "[pytest]\ntestpaths = tests\naddopts = -p e2e_hooks\n")).Affected("e2e/e2e_hooks.py").Doubts);

        // An entry outside the directory that stays in the tree is a doubt of the projects of the tests below it alone - those
        // of no other project - met by a change of what the configuration's project holds, what it loads among them.
        var named = AffectedTree.Of(
            ("services/api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\ntestpaths = [\"tests\", \"../../integration/api\"]\naddopts = \"-p api_hooks\"\n"),
            ("services/api/api_hooks.py", "READY = True\n"),
            ("services/api/tests/test_api.py", "def test_api():\n    assert True\n"),
            ("integration/pyproject.toml", "[project]\nname = \"integration\"\n"),
            ("integration/api/test_flow.py", "def test_flow():\n    assert True\n"),
            ("other/pyproject.toml", "[project]\nname = \"other\"\n"),
            ("other/tests/test_other.py", "def test_other():\n    assert True\n"));
        var bounded = named.Affected("services/api/api_hooks.py");
        var flow = Assert.Single(bounded.Doubts);

        Assert.Equal(["services/api/tests/test_api.py"], bounded.Tests.Select(one => one.Path));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "services/api/pyproject.toml"), (flow.Kind, flow.Path));
        Assert.Equal(["pyproject:integration/pyproject.toml"], flow.Projects);
        Assert.Equal(["integration/api/test_flow.py"], bounded.DoubtTests.Select(one => one.Path));
        Assert.Empty(bounded.Unbounded);
    }

    /// <summary>
    /// The tests below a folder that testpaths entries outside their configurations' directories name are told once a
    /// folder, however many configurations name it: as many projects that each name one shared folder of as many tests take
    /// work linear in them (each step counted, by <see cref="LinearWork.Holds"/>), never the configurations times the tests;
    /// and a change of one project's test meets its own configuration's doubt alone, of the shared folder's project.
    /// </summary>
    [Fact]
    public void AFolderManyConfigurationsNameOutsideTheirDirectories_IsToldOnce()
    {
        static AffectedTree Made(int many)
            => AffectedTree.Of(
            [
                ("e2e/pyproject.toml", "[project]\nname = \"e2e\"\n"),
                .. Enumerable.Range(0, many).SelectMany(at => new[]
                {
                    ($"packages/p{at}/pyproject.toml", $"[project]\nname = \"p{at}\"\n\n[tool.pytest.ini_options]\ntestpaths = [\"tests\", \"../../e2e\"]\n"),
                    ($"packages/p{at}/tests/test_p.py", "def test_p():\n    assert True\n"),
                    ($"e2e/test_{at}.py", $"def test_{at}():\n    assert True\n"),
                }),
            ]);

        var change = new GraphAffecting("packages/p0/tests/test_p.py");

        const int Many = 20;
        var affected = Made(Many).Affected(change);
        var doubt = Assert.Single(affected.Doubts);

        Assert.Equal(["packages/p0/tests/test_p.py"], affected.Tests.Select(one => one.Path));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "packages/p0/pyproject.toml"), (doubt.Kind, doubt.Path));
        Assert.Equal(["pyproject:e2e/pyproject.toml"], doubt.Projects);
        Assert.Equal(Many, affected.DoubtTests.Count);
        Assert.All(affected.DoubtTests, test => Assert.StartsWith("e2e/test_", test.Path, StringComparison.Ordinal));

        LinearWork.Holds(
            many =>
            {
                var made = Made(many);
                return () => Assert.Equal(many, made.Affected(change).DoubtTests.Count);
            },
            Many,
            "configurations that each name one folder outside their directories, of as many tests");
    }

    /// <summary>
    /// A module a configuration of pytest's loads - a plugin its addopts names, found under its pythonpath - is in doubt for
    /// the tests below a folder its testpaths names outside its directory wherever the module lives, outside every folder of
    /// the configuration's projects among them: those tests run with it, as the configuration's own do, which it reaches.
    /// </summary>
    [Fact]
    public void WhatAConfigurationLoadsFromOutsideItsProjects_IsInDoubtForTheTestsOfAFolderItNamesOutside()
    {
        var tree = AffectedTree.Of(
            ("services/api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\npythonpath = [\"../../shared\"]\naddopts = \"-p shared_hooks\"\ntestpaths = [\"tests\", \"../../integration/api\"]\n"),
            ("services/api/tests/test_api.py", "def test_api():\n    assert True\n"),
            ("shared/shared_hooks.py", "READY = True\n"),
            ("integration/pyproject.toml", "[project]\nname = \"integration\"\n"),
            ("integration/api/test_flow.py", "def test_flow():\n    assert True\n"));
        var affected = tree.Affected("shared/shared_hooks.py");
        var flow = Assert.Single(affected.Doubts);

        Assert.Equal(["services/api/tests/test_api.py"], affected.Tests.Select(one => one.Path));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "services/api/pyproject.toml"), (flow.Kind, flow.Path));
        Assert.Equal(["pyproject:integration/pyproject.toml"], flow.Projects);
        Assert.Equal(["integration/api/test_flow.py"], affected.DoubtTests.Select(one => one.Path));
        Assert.Empty(affected.Unbounded);
    }

    /// <summary>
    /// The Python files below a configuration of pytest's are read with what it says pytest collects tests by - python_files,
    /// python_classes, python_functions - so a change of what such a test calls reaches it, and a test only pytest's defaults
    /// name in a module only the configuration collects is none. pytest takes the first configuration it finds from where a run
    /// starts, which nothing says: a file is read with every configuration above it a run may take, each whole - one that sets
    /// nothing pytest's defaults - and with pytest's defaults where none stands at the tree's root, so what one run collects is a
    /// test; a configuration at the root leaves no run to the defaults. A change of the configuration's naming reads the files
    /// below it again. A pattern the reader cannot apply is a doubt of every change below the configuration's projects - of every
    /// test where it is in none.
    /// </summary>
    [Fact]
    public void WhatPytestsNamingNames_IsATestOfTheFilesBelowItsConfiguration()
    {
        const string Naming = "[pytest]\npython_files = check_*.py\npython_classes = Check\npython_functions = check\n";
        var tree = AffectedTree.Of(
            ("shop/pytest.ini", Naming),
            ("shop/cart.py", "def total():\n    return 1\n"),
            ("shop/tests/check_cart.py", "from cart import total\n\n\nclass CheckCart:\n    def check_total(self):\n        assert total()\n\n\ndef check_free():\n    assert total()\n\n\ndef test_old():\n    assert total()\n"),
            ("shop/tests/test_more.py", "from cart import total\n\n\ndef test_more():\n    assert total()\n"),
            ("shop/legacy/pytest.ini", "[pytest]\n"),
            ("shop/legacy/check_old.py", "from cart import total\n\n\ndef check_old():\n    assert total()\n"),
            ("shop/legacy/test_kept.py", "from cart import total\n\n\ndef test_kept():\n    assert total()\n"),
            ("web/tests/check_page.py", "def check_page():\n    assert True\n"),
            ("web/tests/test_page.py", "def test_page():\n    assert True\n"),
            ("api/pyproject.toml", "[project]\nname = \"api\"\n\n[tool.pytest.ini_options]\npython_files = [\"check_*.py\"]\n"),
            ("api/pytest.ini", "[pytest]\n"),
            ("api/check_api.py", "def check_api():\n    assert True\n"));

        // shop's run collects check_cart.py by check, and legacy's check_old.py too, a run started in shop/ taking shop's
        // configuration; a run that finds none - none stands at the root - and legacy's, which sets nothing, collect
        // test_more.py and test_kept.py by pytest's defaults. test_old, a test of no run, is none.
        Assert.Equal(
            ["python:shop.legacy.check_old.check_old", "python:shop.legacy.test_kept.test_kept", "python:shop.tests.check_cart.CheckCart.check_total", "python:shop.tests.check_cart.check_free", "python:shop.tests.test_more.test_more"],
            AffectedTree.Named(tree.Affected("shop/cart.py").Tests));
        Assert.Empty(tree.Affected("web/tests/check_page.py").Tests);
        Assert.Equal(["python:web.tests.test_page.test_page"], AffectedTree.Named(tree.Affected("web/tests/test_page.py").Tests));

        // Of two configurations of one directory, the one pytest takes first - a pytest.ini before a pyproject.toml - alone.
        Assert.Empty(tree.Affected("api/check_api.py").Tests);

        // pytest's defaults again: the files below the configuration are read again, and what only its naming named is no test -
        // check_cart.py no module pytest collects, so its test_old none either.
        var defaults = tree.With(("shop/pytest.ini", "[pytest]\n"));
        Assert.Equal(["python:shop.legacy.test_kept.test_kept", "python:shop.tests.test_more.test_more"], AffectedTree.Named(defaults.Affected("shop/cart.py").Tests));

        // A configuration at the root is taken by every run below it: none is left to pytest's defaults.
        var closed = AffectedTree.Of(
            ("pytest.ini", "[pytest]\npython_files = check_*.py\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/test_lib.py", "from cart import total\n\n\ndef test_lib():\n    assert total()\n"),
            ("lib/check_lib.py", "from cart import total\n\n\ndef test_checked():\n    assert total()\n"));
        Assert.Equal(["python:lib.check_lib.test_checked"], AffectedTree.Named(closed.Affected("lib/cart.py").Tests));

        // pytest reads an INI file's [pytest] alone, by its extension: a pytest.ini that holds only [tool:pytest] is a run of
        // pytest's defaults, and a tox.ini that holds only that is no configuration of pytest's, so a setup.cfg beside it is
        // the one pytest takes there.
        var sections = AffectedTree.Of(
            ("pytest.ini", "[tool:pytest]\npython_functions = check\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/test_lib.py", "from cart import total\n\n\ndef test_lib():\n    assert total()\n\n\ndef check_lib():\n    assert total()\n"),
            ("pkg/tox.ini", "[tool:pytest]\naddopts = -ra\n"),
            ("pkg/setup.cfg", "[metadata]\nname = pkg\n\n[tool:pytest]\npython_files = check_*.py\n"),
            ("pkg/money.py", "def total():\n    return 1\n"),
            ("pkg/check_money.py", "from money import total\n\n\ndef test_total():\n    assert total()\n"));
        Assert.Equal(["python:lib.test_lib.test_lib"], AffectedTree.Named(sections.Affected("lib/cart.py").Tests));
        Assert.Equal(["python:pkg.check_money.test_total"], AffectedTree.Named(sections.Affected("pkg/money.py").Tests));

        var unread = AffectedTree.Of(
            ("lab/pytest.ini", "[pytest]\npython_files = /srv/check_*.py\n"),
            ("lab/util.py", "def helper():\n    return 1\n"),
            ("lab/tests/test_lab.py", "def test_lab():\n    assert True\n"));
        var doubted = unread.Affected("lab/util.py");
        var doubt = Assert.Single(doubted.Doubts);

        Assert.Equal((GraphAffectedDoubts.Unlinked, "lab/pytest.ini"), (doubt.Kind, doubt.Path));
        Assert.Equal([doubt], doubted.Unbounded);
    }

    /// <summary>
    /// A class's methods are named by every run of the tree, for a class built on it may stand in a file another
    /// configuration's run collects, which runs what it inherits by its own naming: so a change of what such a method calls
    /// reaches each test class built on it, though no run of the base's own file names it - a plain class's, or a test class's
    /// whose own runs name only test* - and so does a name such a class binds to a value; the test class itself runs neither, for
    /// none of its own runs names them. A package's <c>__init__.py</c> is collected as any module, where python_files names it
    /// alone: pytest 7 collected its module so too.
    /// </summary>
    [Fact]
    public void AClassesMethods_AreNamedByEveryRunOfTheTree_ForAClassBuiltOnIt()
    {
        var tree = AffectedTree.Of(
            ("suite/pytest.ini", "[pytest]\npython_functions = check\n"),
            ("lib/cart.py", "def total():\n    return 1\n"),
            ("lib/base.py", "from lib.cart import total\n\n\nclass Base:\n    def check_total(self):\n        assert total()\n\n    check_bound = total\n"),
            ("lib/test_base.py", "from lib.cart import total\n\n\nclass TestBase:\n    def check_more(self):\n        assert total()\n\n    check_also = total\n"),
            ("suite/test_shop.py", "from lib.base import Base\nfrom lib.test_base import TestBase\n\n\nclass TestShop(Base):\n    pass\n\n\nclass TestMore(TestBase):\n    pass\n"),
            ("pkg/pytest.ini", "[pytest]\npython_files = __init__.py\n"),
            ("pkg/__init__.py", "from lib.cart import total\n\n\ndef test_init():\n    assert total()\n"),
            ("other/__init__.py", "from lib.cart import total\n\n\ndef test_other():\n    assert total()\n"));

        Assert.Equal(
            [
                "python:pkg.test_init", "python:suite.test_shop.TestMore runs python:lib.test_base.TestBase.check_also",
                "python:suite.test_shop.TestMore runs python:lib.test_base.TestBase.check_more", "python:suite.test_shop.TestShop runs python:lib.base.Base.check_bound",
                "python:suite.test_shop.TestShop runs python:lib.base.Base.check_total",
            ],
            AffectedTree.Named(tree.Affected("lib/cart.py").Tests));
    }

    /// <summary>
    /// What PHPUnit's configuration has it load before any test - its bootstrap - is a change of the package that looks for
    /// it, under each name PHPUnit looks for it by, phpunit.xml.dist among them; where the file stops reading as XML, what it
    /// loads may be any file below the package's folder, so a change of any of them is in doubt for its tests.
    /// </summary>
    [Fact]
    public void WhatPhpUnitsConfigurationLoads_IsAChangeOfItsPackage()
    {
        var tree = AffectedTree.Of(
            ("shop/composer.json", "{ \"name\": \"acme/shop\" }\n"),
            ("shop/phpunit.xml.dist", "<phpunit bootstrap=\"tests/bootstrap.php\">\n</phpunit>\n"),
            ("shop/tests/bootstrap.php", "<?php\n\ndefine('READY', true);\n"),
            ("shop/src/money.php", "<?php\n\nfunction money() { return 1; }\n"),
            ("shop/tests/CartTest.php", "<?php\n\nuse PHPUnit\\Framework\\TestCase;\n\nclass CartTest extends TestCase { public function testAdds(): void { } }\n"));

        Assert.Equal(["shop/tests/CartTest.php"], tree.Affected("shop/tests/bootstrap.php").Tests.Select(test => test.Path));

        var broken = tree.With(("shop/phpunit.xml.dist", "<phpunit bootstrap=\"tests/bootstrap.php\">\n  <testsuites>\n</phpunit>\n")).Affected("shop/src/money.php");
        var doubt = Assert.Single(broken.Doubts);

        Assert.Equal((GraphAffectedDoubts.Unlinked, "shop/phpunit.xml.dist"), (doubt.Kind, doubt.Path));
        Assert.Equal(["shop/tests/CartTest.php"], broken.DoubtTests.Select(test => test.Path));
    }

    /// <summary>
    /// A test a helper of another file makes runs in the file whose code calls the helper - through each function that calls
    /// it in turn - so that file is what it is listed by, never the helper's; and a change of the group that calls the helper
    /// reaches it, for it runs there. One a helper nothing linked calls makes is no test listed but a doubt: which file runs
    /// it is not known.
    /// </summary>
    [Fact]
    public void ATestAHelperOfAnotherFileMakes_RunsInTheFileThatCallsIt()
    {
        var tree = AffectedTree.Of(
            ("package.json", "{ \"name\": \"shop\" }\n"),
            ("test/shared.js", "export function behavesLikeACart(make) {\n  it('adds', () => { make().add(1); });\n}\nexport function viaAnother(make) {\n  behavesLikeACart(make);\n}\nexport function unused() {\n  it('never', () => {});\n}\n"),
            ("test/cart.test.js", "import { behavesLikeACart } from './shared.js';\ndescribe('Cart', () => {\n  behavesLikeACart(() => ({ add() {} }));\n});\n"),
            ("test/order.test.js", "import { viaAnother } from './shared.js';\ndescribe('Order', () => {\n  viaAnother(() => ({ add() {} }));\n});\n"));

        var affected = tree.Affected("test/shared.js");
        var made = Assert.Single(affected.Tests);

        Assert.Equal("test/shared.js", made.Path);
        Assert.Equal(["test/cart.test.js", "test/order.test.js"], made.Files);

        var doubt = Assert.Single(affected.Doubts);
        Assert.Equal((GraphAffectedDoubts.Unlinked, "test/shared.js"), (doubt.Kind, doubt.Path));
        Assert.EndsWith(".unused.'never'", doubt.Id, StringComparison.Ordinal);

        // A change of the group that calls the helper - itself, or through a function - runs what the helper makes in it.
        Assert.Contains(tree.Affected("test/cart.test.js").Tests, test => test.Path == "test/shared.js");
        Assert.Contains(tree.Affected("test/order.test.js").Tests, test => test.Path == "test/shared.js");
    }

    /// <summary>
    /// A test* name a pytest file binds to a value - <c>test_one = make(1)</c> - is a test that runs what the value is: a
    /// change of make reaches it. One bound to a value that says nothing of what it runs may run any code of its project, so
    /// a change of any file below the project's folder is in doubt for its tests.
    /// </summary>
    [Fact]
    public void ATestBoundToAValue_IsReachedByWhatTheValueCalls()
    {
        var tree = AffectedTree.Of(
            ("pyproject.toml", "[project]\nname = \"shop\"\n"),
            ("tests/helpers.py", "def make(n):\n    def check():\n        assert n\n    return check\n"),
            ("tests/test_bound.py", "from helpers import make\n\ntest_one = make(1)\ntest_other = CASES[0]\n"));

        var affected = tree.Affected("tests/helpers.py", "python:tests.helpers.make");
        var doubt = Assert.Single(affected.Doubts);

        Assert.Contains(affected.Tests, test => test.Id.EndsWith(".test_one", StringComparison.Ordinal));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "tests/test_bound.py"), (doubt.Kind, doubt.Path));
        Assert.Contains(affected.DoubtTests, test => test.Id.EndsWith(".test_other", StringComparison.Ordinal));
    }

    /// <summary>
    /// A use of a macro of the project's own that writes a framework's test - another file's, given arguments and a body
    /// where a declaration stands - is a test where it is used, reached by a change of the macro's file through what it
    /// includes as by what its body calls, and the macro no test of its own: so the file that uses it is what the test is
    /// listed by; a use of a macro whose text writes such a macro of another file is one as well. A use of a macro no file
    /// of the tree defines is no test but a doubt of whether it is one.
    /// </summary>
    [Fact]
    public void AUseOfAMacroThatWritesATest_IsATestWhereItIsUsed()
    {
        var tree = AffectedTree.Of(
            ("tests/cart_test.h", "#pragma once\n#include <gtest/gtest.h>\n#define CART_TEST(name) TEST(Cart, name)\n"),
            ("tests/cart.h", "void add();\n"),
            ("tests/cart_test.cpp", "#include \"cart_test.h\"\n#include \"cart.h\"\nCART_TEST(Adds)\n{\n    add();\n}\nBENCH_CASE(Speed)\n{\n    add();\n}\n"),
            ("tests/base_test.h", "#pragma once\n#include <gtest/gtest.h>\n#define BASE_TEST(name) TEST(Base, name)\n"),
            ("tests/shop_test.h", "#pragma once\n#include \"base_test.h\"\n#define SHOP_TEST(name) BASE_TEST(name)\n"),
            ("tests/shop_test.cpp", "#include \"shop_test.h\"\n#include \"cart.h\"\nSHOP_TEST(Pays)\n{\n    add();\n}\n"));

        Assert.Equal("tests/cart_test.cpp", Assert.Single(tree.Affected("tests/cart_test.h").Tests).Path);

        // A macro whose text writes another file's that writes a test writes one too, and that one is what its uses are made of.
        Assert.Equal("tests/shop_test.cpp", Assert.Single(tree.Affected("tests/base_test.h").Tests).Path);
        Assert.Equal("tests/shop_test.cpp", Assert.Single(tree.Affected("tests/shop_test.h").Tests).Path);

        var called = tree.Affected("tests/cart.h");
        var doubt = Assert.Single(called.Doubts);

        Assert.Equal(["tests/cart_test.cpp", "tests/shop_test.cpp"], called.Tests.Select(test => test.Path).Order(StringComparer.Ordinal));
        Assert.Equal((GraphAffectedDoubts.Unlinked, "tests/cart_test.cpp"), (doubt.Kind, doubt.Path));
        Assert.Contains("BENCH_CASE", doubt.Id, StringComparison.Ordinal);
    }

    // ---- Any size ----

    /// <summary>
    /// A chain of calls, a chain of types and a ring of both of any length are walked to their end on no thread's stack,
    /// each place once: twenty thousand calls deep, a test is reached, and so is one a base twenty thousand types up
    /// declares, by its changes told of it. The work is linear in the length - each node the sets' pass meets, way it
    /// follows and node of a set it closes, each place the walk settles and step it follows, each set, place and source of
    /// the reach a counted step (<see cref="LinearWork.Holds"/>), never a clock.
    /// </summary>
    [Fact]
    public void AChainAndARing_OfAnyLength_AreWalkedToTheirEnd()
    {
        static (CodebaseAffected Called, GraphAffecting[] Changes, CodebaseAffected Run) Walked(int deep)
        {
            var calls = new StringBuilder("public static class Calls\n{\n");
            var types = new StringBuilder("public class T0 { public T0() { } [Fact] public void Runs() { } }\n");

            for (var at = 0; at < deep; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ C{(at + 1) % deep}(); }}\n");
                types.Append(CultureInfo.InvariantCulture, $"public class T{at + 1} : T{at} {{ }}\n");
            }

            var tree = AffectedTree.Of(
                ("src/Calls.cs", calls.Append("}\n").ToString()),
                ("tests/Types.cs", types.ToString()),
                ("tests/CallTests.cs", $"public class CallTests {{ [Fact] public void Reaches() {{ Calls.C{deep / 2}(); }} }}\n"));

            var changes = Enumerable.Range(0, 100).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
            return (tree.Affected(changes), changes, tree.Affected("tests/Types.cs", "csharp:T0.Runs()"));
        }

        LinearWork.Holds(deep => () => Walked(deep), 200, "a chain of calls and a ring of types walked to their end");

        const int Deep = 20_000;
        var (called, changes, run) = Walked(Deep);
        var test = Assert.Single(called.Tests);

        Assert.Equal("csharp:CallTests.Reaches()", test.Id);
        Assert.Equal(changes, called.ChangesOf(test));

        Assert.Equal(Deep + 1, run.Tests.Count);
        Assert.Contains($"csharp:T{Deep} runs csharp:T0.Runs()", AffectedTree.Named(run.Tests));
    }

    /// <summary>
    /// A hub that thousands of changes lead to, and thousands of tests are reached from, is gone through once: each test is
    /// told with every change in work linear in the changes and the tests - each set, place, arrival and source read of the
    /// reach (gathered, sorted, kept once, hashed), each node, way and place the walk and the sets' pass go through a
    /// counted step (<see cref="LinearWork.Holds"/>) - as those the same changes reach share one list of them. The reach is
    /// the orders of its sources, never a bit a change as wide as all of them: <see cref="AReach_IsTheOrdersOfItsSources_NeverAnArrayAsWideAsTheBatch"/>.
    /// </summary>
    [Fact]
    public void AHub_ThousandsOfChangesAndOfTestsMeetAt_IsGoneThroughOnce()
    {
        static void GoneThrough(int wide)
        {
            var calls = new StringBuilder("public static class Calls\n{\n    public static void Hub()\n    {\n");
            var tests = new StringBuilder("public class HubTests\n{\n");

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"        C{at}();\n");
                tests.Append(CultureInfo.InvariantCulture, $"    [Fact] public void T{at}() {{ Calls.Hub(); }}\n");
            }

            calls.Append("    }\n\n");

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ }}\n");
            }

            var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/HubTests.cs", tests.Append("}\n").ToString()));
            var changes = Enumerable.Range(0, wide).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
            var affected = tree.Affected(changes);

            Assert.Equal(wide, affected.Tests.Count);
            Assert.Empty(affected.Untested);

            var reaching = affected.ChangesOf(affected.Tests[0]);

            Assert.Equal(changes, reaching);
            Assert.All(affected.Tests, test => Assert.Same(reaching, affected.ChangesOf(test)));
        }

        LinearWork.Holds(wide => () => GoneThrough(wide), 100, "a hub that thousands of changes and of tests meet at");

        const int Wide = 5_000;
        var calls = new StringBuilder("public static class Calls\n{\n    public static void Hub()\n    {\n");
        var tests = new StringBuilder("public class HubTests\n{\n");

        for (var at = 0; at < Wide; at++)
        {
            calls.Append(CultureInfo.InvariantCulture, $"        C{at}();\n");
            tests.Append(CultureInfo.InvariantCulture, $"    [Fact] public void T{at}() {{ Calls.Hub(); }}\n");
        }

        calls.Append("    }\n\n");

        for (var at = 0; at < Wide; at++)
        {
            calls.Append(CultureInfo.InvariantCulture, $"    public static void C{at}() {{ }}\n");
        }

        var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/HubTests.cs", tests.Append("}\n").ToString()));
        var changes = Enumerable.Range(0, Wide).Select(at => new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.C{at}()" }).ToArray();
        var affected = tree.Affected(changes);

        Assert.Equal(Wide, affected.Tests.Count);
        Assert.Empty(affected.Untested);

        var reaching = affected.ChangesOf(affected.Tests[0]);

        Assert.Equal(changes, reaching);
        Assert.All(affected.Tests, test => Assert.Same(reaching, affected.ChangesOf(test)));
    }

    /// <summary>
    /// What a function makes to run where it is called is gone through once, however many call it: a registry that calls
    /// as many helpers, each making a test, as there are functions calling the registry, each from a group of a file of its
    /// own - a change of the registry reaches every group, and each group's tests - takes work linear in the groups and the
    /// tests together (each step counted, by <see cref="LinearWork.Holds"/>), never a walk of what the registry makes from
    /// each group, nor a walk of every caller for each helper to tell the files its test runs in: those are told once a
    /// function, and every helper the registry alone calls shares the registry's, the same set.
    /// </summary>
    [Fact]
    public void WhatAFunctionMakes_IsGoneThroughOnce_HoweverManyCallIt()
    {
        static AffectedTree Made(int many)
        {
            var shared = new StringBuilder();
            var files = new List<(string Path, string Text)> { ("package.json", "{ \"name\": \"shop\" }\n") };

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"export function make{at}() {{\n  it('t{at}', () => {{}});\n}}\n");
            }

            shared.Append("export function registry() {\n");

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"  make{at}();\n");
            }

            shared.Append("}\n");

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"export function via{at}() {{\n  registry();\n}}\n");
                files.Add(($"test/g{at}.test.js", $"import {{ via{at} }} from './shared.js';\ndescribe('G{at}', () => {{\n  via{at}();\n}});\n"));
            }

            files.Add(("test/shared.js", shared.ToString()));
            return AffectedTree.Of([.. files]);
        }

        LinearWork.Holds(
            many =>
            {
                var tree = Made(many);
                return () => Assert.Equal(many, tree.Affected("test/shared.js", "javascript:test/shared.js.registry").Tests.Count);
            },
            20,
            "a registry of helpers that many groups call");

        const int Many = 50;
        var affected = Made(Many).Affected("test/shared.js", "javascript:test/shared.js.registry");

        Assert.Equal(Many, affected.Tests.Count);
        Assert.Equal([.. Enumerable.Range(0, Many).Select(at => $"test/g{at}.test.js").Order(StringComparer.Ordinal)], affected.Tests[0].Files);
        Assert.All(affected.Tests, test => Assert.Same(affected.Tests[0].Files, test.Files));
        Assert.Empty(affected.Doubts);
    }

    /// <summary>
    /// What a set of candidates makes to run where it is called is told once a set, however many tests call it: with a
    /// function that makes a test where it is called somewhere in the tree, as many tests as a name has declarations, each
    /// calling it - a change of one declaration reaches every test - take work linear in the tests and the declarations
    /// together (each step counted, by <see cref="LinearWork.Holds"/>), never each test asking each declaration.
    /// </summary>
    [Fact]
    public void WhatASetOfCandidatesMakes_IsToldOnce_HoweverManyTestsCallIt()
    {
        static AffectedTree Made(int many)
        {
            var models = new StringBuilder();
            var tests = new StringBuilder("import { make } from './shared.js';\ndescribe('G', () => {\n  make();\n");

            for (var at = 0; at < many; at++)
            {
                models.Append(CultureInfo.InvariantCulture, $"export class C{at} {{\n  save() {{\n    return {at};\n  }}\n}}\n");
                tests.Append(CultureInfo.InvariantCulture, $"  it('t{at}', () => {{\n    thing.save();\n  }});\n");
            }

            tests.Append("});\n");

            return AffectedTree.Of(
                ("package.json", "{ \"name\": \"shop\" }\n"),
                ("src/models.js", models.ToString()),
                ("test/shared.js", "export function make() {\n  it('made', () => {});\n}\n"),
                ("test/g.test.js", tests.ToString()));
        }

        const int Many = 20;
        var tree = Made(Many);
        Assert.True(tree.Queries.IsCandidates(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, [.. Enumerable.Range(0, Many).Select(at => $"javascript:src/models.js.C{at}.save").Order(StringComparer.Ordinal)])));
        Assert.Equal(Many, tree.Affected("src/models.js", "javascript:src/models.js.C0.save").Tests.Count);

        LinearWork.Holds(
            many =>
            {
                var made = Made(many);
                return () => Assert.Equal(many, made.Affected("src/models.js", "javascript:src/models.js.C0.save").Tests.Count);
            },
            Many,
            "tests that each call a set of as many candidates");
    }

    /// <summary>
    /// Functions that make a test where they are called, reached through a set of candidates, are told through the set
    /// once: as many classes whose method of one name makes a test where it is called as groups, each in a file of its own,
    /// calling that name on a value - what each group calls that makes tests is the set, and every method's test runs in
    /// every group's file, one set of files shared by all - take work linear in the methods and the groups together (each
    /// step counted, by <see cref="LinearWork.Holds"/>), never each group each method, nor each method each group.
    /// </summary>
    [Fact]
    public void FunctionsMakingTestsThroughASetOfCandidates_AreToldThroughTheSetOnce()
    {
        static (CodebaseAffectedIndex Index, string Set, List<string> Groups, List<string> Tests) Made(int many)
        {
            var shared = new StringBuilder();
            var files = new List<(string Path, string Text)> { ("package.json", "{ \"name\": \"shop\" }\n") };

            for (var at = 0; at < many; at++)
            {
                shared.Append(CultureInfo.InvariantCulture, $"export class C{at} {{\n  shared() {{\n    it('made{at}', () => {{}});\n  }}\n}}\n");
                files.Add(($"test/g{at}.test.js", $"describe('G{at}', () => {{\n  thing.shared();\n}});\n"));
            }

            files.Add(("test/shared.js", shared.ToString()));

            var queries = AffectedTree.Of([.. files]).Queries;
            var set = CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, [.. Enumerable.Range(0, many).Select(at => $"javascript:test/shared.js.C{at}.shared").Order(StringComparer.Ordinal)]);

            return (
                queries.Affecting,
                set,
                [.. queries.StepsWalked(set, [(GraphSide.In, CodeEdgeKinds.Calls)]).Select(step => step.To)],
                [.. Enumerable.Range(0, many).SelectMany(at => queries.Affecting.MadeBy($"javascript:test/shared.js.C{at}.shared"))]);
        }

        const int Many = 20;
        var (index, set, groups, made) = Made(Many);

        Assert.Equal((Many, Many), (groups.Count, made.Count));
        Assert.All(groups, group => Assert.Equal([set], index.MakingCalled(group)));
        Assert.Equal([.. Enumerable.Range(0, Many).Select(at => $"javascript:test/shared.js.C{at}.shared").Order(StringComparer.Ordinal)], index.MakingCalled(set).Order(StringComparer.Ordinal));

        var files = index.CalledIn(made[0]);
        Assert.Equal([.. Enumerable.Range(0, Many).Select(at => $"test/g{at}.test.js").Order(StringComparer.Ordinal)], files);
        Assert.All(made, test => Assert.Same(files, index.CalledIn(test)));

        LinearWork.Holds(
            many =>
            {
                var (each, _, calling, tests) = Made(many);
                return () =>
                {
                    Assert.All(calling, group => Assert.Single(each.MakingCalled(group)));
                    Assert.All(tests, test => Assert.Equal(many, each.CalledIn(test)!.Count));
                };
            },
            Many,
            "as many methods of one name making tests where they are called as groups calling it");
    }

    /// <summary>
    /// What calls a set of candidates from inside one of its members - a test that member makes - calls every other member,
    /// which the link cannot tell it from, so their tests run in its file too; and is the own of the one it is inside, as a
    /// caller a function declares itself is never its caller, so that one's tests run where the rest of the set is called
    /// alone.
    /// </summary>
    [Fact]
    public void WhatCallsASetFromInsideOneOfItsMembers_CallsEveryOtherMember_NeverTheOneItIsIn()
    {
        var index = AffectedTree.Of(
            ("package.json", "{ \"name\": \"shop\" }\n"),
            ("test/shared.js", "export class C0 {\n  shared() {\n    it('made0', () => {\n      thing.shared();\n    });\n  }\n}\nexport class C1 {\n  shared() {\n    it('made1', () => {});\n  }\n}\n"),
            ("test/g.test.js", "describe('G', () => {\n  thing.shared();\n});\n")).Queries.Affecting;

        var (made0, made1) = (Assert.Single(index.MadeBy("javascript:test/shared.js.C0.shared")), Assert.Single(index.MadeBy("javascript:test/shared.js.C1.shared")));
        Assert.Equal(["test/g.test.js"], index.CalledIn(made0));
        Assert.Equal(["test/g.test.js", "test/shared.js"], index.CalledIn(made1));
    }

    /// <summary>
    /// A mark that what its code loads may be any file of its projects is met once a batch of changes, however many changes
    /// stand below its projects' folders: as many runner configurations no project holds that stop reading - each a doubt
    /// of every test, met at the tree's root - and as many changed documents, each in a folder of its own, take work linear
    /// in the marks and the changes together (each step counted, by <see cref="LinearWork.Holds"/>), never the marks times the
    /// changes; and each doubt is met by every change.
    /// </summary>
    [Fact]
    public void AMarkOfAnyFileOfItsProjects_IsMetOnceABatch_WithEveryChangeBelowIt()
    {
        static (AffectedTree Tree, GraphAffecting[] Changes) Made(int many)
            => (AffectedTree.Of([.. Enumerable.Range(0, many).SelectMany(at => new[] { ($"cfg{at}/.mocharc.json", "{ \"require\": [\n"), ($"docs{at}/a.md", $"# A {at}\n") })]),
                [.. Enumerable.Range(0, many).Select(at => new GraphAffecting($"docs{at}/a.md"))]);

        LinearWork.Holds(
            many =>
            {
                var (tree, changes) = Made(many);
                return () => Assert.Equal(many, tree.Affected(changes).Doubts.Count);
            },
            20,
            "runner configurations that stop and documents changed in folders of their own");

        const int Many = 30;
        var (tree, changes) = Made(Many);
        var affected = tree.Affected(changes);

        Assert.Equal(Many, affected.Doubts.Count);
        Assert.All(affected.Doubts, doubt => Assert.Equal((GraphAffectedDoubts.Unlinked, 0), (doubt.Kind, doubt.Projects.Count)));
        Assert.All(affected.Doubts, doubt => Assert.Equal(changes, affected.ChangesOf(doubt)));
        Assert.Equal(affected.Doubts, affected.Unbounded);
    }

    /// <summary>
    /// What a change met before a batch of the marks that what their code loads may be any file of their projects, and
    /// meets no more, is kept with it (<see cref="CodebaseAffected.Before"/>): a mark the batch took away, above a file read
    /// still, and every mark above a file no longer read - but not one the marks above the file then cover: one that names
    /// no project, or ones that name each of its projects between them. Each folder is told once a batch: as many runner
    /// configurations no project holds that stop reading, half of them mended by the batch, and as many documents changed in
    /// folders of their own take work linear in them (each step counted, by <see cref="LinearWork.Holds"/>), never the marks
    /// times the changes - and so do as many of one project's, its other half naming it still, whose changed marks above its
    /// folder are told once for every document below it, and as many documents taken out, each in a folder below the last
    /// one's, whose marks above are told once a folder from the folder above it; and a document changed deep below as many
    /// marks the batch took away, which the folders between keep whole.
    /// </summary>
    [Fact]
    public void WhatABatchTookAwayOfTheMarksOfAnyFile_IsKeptWithEachChangeThatMetIt_UnlessStillCovered()
    {
        const string Stops = "{ \"require\": [\n";
        const string Mended = "{ \"require\": [] }\n";

        // One configuration mended: each document met it before and meets it no more; one taken out met it, and all it met.
        var before = AffectedTree.Of(("cfg/.mocharc.json", Stops), ("docs0/a.md", "# A\n"), ("docs1/a.md", "# B\n"));
        GraphAffecting[] documents = [new("docs0/a.md"), new("docs1/a.md")];

        Assert.All(
            before.Before(before.With(("cfg/.mocharc.json", Mended)), documents).Changes,
            was => Assert.Equal([(GraphAffectedDoubts.Unlinked, "cfg/.mocharc.json", 0)], was.Doubts.Select(doubt => (doubt.Kind, doubt.Path, doubt.Projects.Count))));
        var taken = before.Before(before.Without("docs0/a.md"), documents).Changes;

        Assert.Equal([(GraphAffectedDoubts.Unlinked, "cfg/.mocharc.json")], taken[0].Doubts.Select(doubt => (doubt.Kind, doubt.Path)));
        Assert.Empty(taken[1].Doubts);

        // Of a project's two, the one left names the project: a change below it is still in doubt for the same tests.
        var project = AffectedTree.Of(
            ("web/package.json", "{ \"name\": \"web\" }\n"),
            ("web/.mocharc.json", Stops),
            ("web/tools/.mocharc.json", Stops),
            ("web/docs/a.md", "# A\n"));
        GraphAffecting[] document = [new("web/docs/a.md")];

        Assert.Empty(Assert.Single(project.Before(project.With(("web/.mocharc.json", Mended)), document).Changes).Doubts);
        Assert.Equal(
            ["web/.mocharc.json", "web/tools/.mocharc.json"],
            Assert.Single(project.Before(project.With(("web/.mocharc.json", Mended), ("web/tools/.mocharc.json", Mended)), document).Changes).Doubts.Select(doubt => doubt.Path).Order(StringComparer.Ordinal));

        static (AffectedTree Before, AffectedTree After, GraphAffecting[] Changes) Made(int many)
        {
            var before = AffectedTree.Of([.. Enumerable.Range(0, many).SelectMany(at => new[] { ($"cfg{at}/.mocharc.json", Stops), ($"docs{at}/a.md", $"# A {at}\n") })]);
            var after = before.With([.. Enumerable.Range(0, many / 2).Select(at => ($"cfg{at}/.mocharc.json", Mended))]);

            return (before, after, [.. Enumerable.Range(0, many).Select(at => new GraphAffecting($"docs{at}/a.md")), .. Enumerable.Range(0, many / 2).Select(at => new GraphAffecting($"cfg{at}/.mocharc.json"))]);
        }

        LinearWork.Holds(
            many =>
            {
                var (was, now, changes) = Made(many);
                return () => Assert.All(was.Before(now, changes).Changes.Take(many), one => Assert.Empty(one.Doubts));
            },
            20,
            "runner configurations that stop, half of them mended, and documents changed in folders of their own");

        static (AffectedTree Before, AffectedTree After, GraphAffecting[] Changes) Within(int many)
        {
            var before = AffectedTree.Of([("web/package.json", "{ \"name\": \"web\" }\n"), .. Enumerable.Range(0, many).SelectMany(at => new[] { ($"web/cfg{at}/.mocharc.json", Stops), ($"web/docs{at}/a.md", $"# A {at}\n") })]);
            var after = before.With([.. Enumerable.Range(0, many / 2).Select(at => ($"web/cfg{at}/.mocharc.json", Mended))]);

            return (before, after, [.. Enumerable.Range(0, many).Select(at => new GraphAffecting($"web/docs{at}/a.md"))]);
        }

        LinearWork.Holds(
            many =>
            {
                var (was, now, changes) = Within(many);
                return () => Assert.All(was.Before(now, changes).Changes, one => Assert.Empty(one.Doubts));
            },
            20,
            "a project's runner configurations that stop, half of them mended, and documents changed in folders of their own below it");

        static (AffectedTree Before, AffectedTree After, GraphAffecting[] Changes) Deep(int many)
        {
            List<string> documents = [.. Enumerable.Range(0, many).Select(at => string.Join('/', Enumerable.Range(0, at + 1).Select(one => $"d{one}")) + "/a.md")];
            var before = AffectedTree.Of([("cfg/.mocharc.json", Stops), .. documents.Select(path => (path, $"# {path}\n"))]);

            return (before, before.Without([.. documents]), [.. documents.Select(path => new GraphAffecting(path))]);
        }

        LinearWork.Holds(
            many =>
            {
                var (was, now, changes) = Deep(many);
                return () => Assert.All(was.Before(now, changes).Changes, one => Assert.Equal(["cfg/.mocharc.json"], one.Doubts.Select(doubt => doubt.Path)));
            },
            20,
            "documents taken out, each in a folder below the last one's, under a runner configuration no project holds");

        static (AffectedTree Before, AffectedTree After, GraphAffecting[] Changes) Below(int many)
        {
            var document = string.Join('/', Enumerable.Range(0, many).Select(at => $"d{at}")) + "/a.md";
            var before = AffectedTree.Of([(document, "# A\n"), .. Enumerable.Range(0, many).Select(at => ($"cfg{at}/.mocharc.json", Stops))]);

            return (before, before.With([.. Enumerable.Range(0, many).Select(at => ($"cfg{at}/.mocharc.json", Mended))]), [new GraphAffecting(document)]);
        }

        LinearWork.Holds(
            many =>
            {
                var (was, now, changes) = Below(many);
                return () => Assert.Equal(many, Assert.Single(was.Before(now, changes).Changes).Doubts.Count);
            },
            20,
            "runner configurations that stop, all mended, and a document changed as many folders deep");
    }

    /// <summary>
    /// A test a hub reaches and one of the hub's changes reach too is told by the hub's own list, not a copy of it made
    /// for what the change added - which was nothing: one list wherever the changes that reach are the same.
    /// </summary>
    [Fact]
    public void ATestReachedByAHubAndByOneOfItsChanges_SharesTheHubsListOfChanges()
    {
        var tree = AffectedTree.Of(
            ("src/Calls.cs", """
                public static class Calls
                {
                    public static void Hub()
                    {
                        A();
                        B();
                    }

                    public static void A() { }
                    public static void B() { }
                }
                """),
            ("tests/HubTests.cs", """
                public class HubTests
                {
                    [Fact] public void ByTheHub() { Calls.Hub(); }
                    [Fact] public void ByTheHubAndByA() { Calls.Hub(); Calls.A(); }
                }
                """));

        var a = new GraphAffecting("src/Calls.cs") { Id = "csharp:Calls.A()" };
        var b = new GraphAffecting("src/Calls.cs") { Id = "csharp:Calls.B()" };
        var affected = tree.Affected(a, b);

        Assert.Equal(["csharp:HubTests.ByTheHub()", "csharp:HubTests.ByTheHubAndByA()"], AffectedTree.Named(affected.Tests));

        var byTheHub = affected.ChangesOf(affected.Tests[0]);
        var byBoth = affected.ChangesOf(affected.Tests[1]);

        Assert.Equal([a, b], byTheHub);
        Assert.Equal([a, b], byBoth);
        Assert.Same(byTheHub, byBoth);
    }

    /// <summary>
    /// What a batch's reach costs in memory grows with its changes, never with their square: a change is one order in
    /// the reach of a set, never a bit in an array as wide as the batch. Changes that reach no test are sources each -
    /// they are asked of the first test that is asked - so of 1,024 of them and one tested, of 2,048 and of 4,096, the
    /// first asking allocates under 200 bytes a change more than 1,024's (measured: 6 and 13; a bit a change adds 128 and
    /// 384), its bytes a count, never a clock.
    /// </summary>
    [Fact]
    public void AReach_IsTheOrdersOfItsSources_NeverAnArrayAsWideAsTheBatch()
    {
        static long Bytes(int wide)
        {
            var calls = new StringBuilder("public static class Calls\n{\n    public static void Tested() { }\n");
            var changes = new List<GraphAffecting> { new("src/Calls.cs") { Id = "csharp:Calls.Tested()" } };

            for (var at = 0; at < wide; at++)
            {
                calls.Append(CultureInfo.InvariantCulture, $"    public static void U{at}() {{ }}\n");
                changes.Add(new GraphAffecting("src/Calls.cs") { Id = $"csharp:Calls.U{at}()" });
            }

            var tree = AffectedTree.Of(("src/Calls.cs", calls.Append("}\n").ToString()), ("tests/CallTests.cs", "public class CallTests { [Fact] public void One() { Calls.Tested(); } }\n"));
            var affected = tree.Affected([.. changes]);
            var test = Assert.Single(affected.Tests);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var reaching = affected.ChangesOf(test);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(changes[0], Assert.Single(reaching));
            return allocated;
        }

        const int Narrow = 1_024;
        var narrow = Bytes(Narrow) / (double)Narrow;

        foreach (var wide in new[] { 2 * Narrow, 4 * Narrow })
        {
            var grown = Bytes(wide) / (double)wide - narrow;

            Assert.True(grown < 200, $"the first asking of {wide:N0} changes allocated {grown:F0} bytes a change more than {Narrow:N0}'s: more than 200");
        }
    }

    /// <summary>An SDK project's text, with <paramref name="items"/> in one group.</summary>
    private static string Project(string items = "") => $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{items}</ItemGroup></Project>\n";

    /// <summary>The ids of the tests of <paramref name="type"/> named in <paramref name="names"/>, by a comma, in order.</summary>
    private static IEnumerable<string> Tests(string type, string names) => names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => $"csharp:{type}.{name}()");
}
