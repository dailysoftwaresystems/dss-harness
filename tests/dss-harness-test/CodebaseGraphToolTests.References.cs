using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using Xunit;

namespace DssHarness.Tests;

/// <summary>What the <c>graph</c> tool shows of what names a declaration: each reference at its line, in the repository's code or of a declaration outside it.</summary>
public sealed partial class CodebaseGraphToolTests
{
    private const string Env = "namespace Demo;\n\npublic static class Env\n{\n    public static string? Home() => System.Environment.GetEnvironmentVariable(\"HOME\");\n\n    public static string? Machine()\n    {\n        return System.Environment.GetEnvironmentVariable(\"NAME\", System.EnvironmentVariableTarget.Machine);\n    }\n}\n";

    /// <summary>Who names a node, and what a change of it reaches.</summary>
    public sealed class References
    {
        /// <summary>
        /// A declaration outside the repository is asked by its name, whole or by its last places, every overload one name: how many references
        /// name it, then each at its line with its code. One relation gives those of its kind; a name several declarations end with is answered with
        /// each; and one the repository's code names nowhere is no node, and searched by text. Red where what a compiler bound outside is only text.
        /// </summary>
        [Fact]
        public async Task ADeclarationOutsideTheRepository_IsGivenEachReferenceAtItsLine()
        {
            using var tree = await TreeAsync(("src/Env.cs", Env), ("tests/EnvTests.cs", "namespace Demo.Tests;\n\npublic sealed class EnvTests\n{\n    public string Of() => System.IO.File.ReadAllText(\"a\") + string.Join(\",\", System.IO.File.Exists(\"b\"), System.IO.Directory.Exists(\"b\"));\n}\n"));
            var queries = await QueriesAsync(tree);
            var tool = Tool(tree, queries);
            string Handle(string symbol) => CardOf(queries, symbol).Handle;

            var body = "2 reference(s) in 1 file(s): src/ 2\n"
                + $"src/Env.cs\n  {Handle("Demo.Env.Home")} Env.Home\n    5 public static string? Home() => System.Environment.GetEnvironmentVariable(\"HOME\");\n"
                + $"  {Handle("Demo.Env.Machine")} Env.Machine\n    9 return System.Environment.GetEnvironmentVariable(\"NAME\", System.EnvironmentVariableTarget.Machine);";

            Assert.Equal($"System.Environment.GetEnvironmentVariable, outside the repository: {body}", (await AskAsync(tool, """{"op":"node","symbol":"Environment.GetEnvironmentVariable"}""")).Text);
            Assert.Equal($"callers of System.Environment.GetEnvironmentVariable, outside the repository: {body}", (await AskAsync(tool, """{"op":"related","symbol":"System.Environment.GetEnvironmentVariable","relation":"callers"}""")).Text);
            Assert.Equal(
                "no node is users of 'System.Environment.GetEnvironmentVariable', outside the repository; node gives whatever names it",
                (await AskAsync(tool, """{"op":"related","symbol":"GetEnvironmentVariable","relation":"users"}""")).Text);
            Assert.Equal(
                "'Exists' is not one name outside the repository: 2 declaration(s) carry it - ask again by one of them\n  System.IO.Directory.Exists\n  System.IO.File.Exists",
                (await AskAsync(tool, """{"op":"node","symbol":"Exists"}""")).Text);
            Assert.StartsWith("'System.IO.File.Delete' is not a node the view holds\ntext: no line holds 'Delete' (whole word, same case)", (await AskAsync(tool, """{"op":"node","symbol":"System.IO.File.Delete"}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// A Python name an import binds to a module of no file of the tree is outside it, whatever way it is imported by; one of the tree's own modules
        /// is not, though a file of the same name stands elsewhere. Red where a file's own imports name nothing, or a module of the tree is taken as
        /// outside it.
        /// </summary>
        [Fact]
        public async Task APythonNameAnImportBindsToNoFileOfTheTree_IsOutsideIt()
        {
            using var tree = await ByNamesAsync(
                "python",
                ("shop/__init__.py", string.Empty),
                ("shop/keys.py", "import msvcrt\nfrom typing_extensions import TypeIs\nfrom shop.types import Kind\n\n\ndef read():\n    return msvcrt.getwch()\n\n\ndef named(value) -> TypeIs[int]:\n    return Kind(value)\n"),
                ("shop/types.py", "from types import SimpleNamespace\n\n\nclass Kind:\n    def __init__(self, value):\n        self.held = SimpleNamespace(value=value)\n"));
            var tool = Tool(tree, await QueriesAsync(tree));

            Assert.Matches("^callers of msvcrt\\.getwch, outside the repository: 1 reference\\(s\\) in 1 file\\(s\\): shop/ 1\nshop/keys\\.py\n  [0-9a-f]{6} read\n    7 return msvcrt\\.getwch\\(\\)$", (await AskAsync(tool, """{"op":"related","symbol":"msvcrt.getwch","relation":"callers"}""")).Text);
            Assert.Matches("^typing_extensions\\.TypeIs, outside the repository: 1 reference\\(s\\) in 1 file\\(s\\): shop/ 1\nshop/keys\\.py\n  [0-9a-f]{6} named\n    10 def named", (await AskAsync(tool, """{"op":"node","symbol":"TypeIs"}""")).Text);
            Assert.StartsWith("types.SimpleNamespace, outside the repository: 1 reference(s)", (await AskAsync(tool, """{"op":"node","symbol":"SimpleNamespace"}""")).Text, StringComparison.Ordinal);
            Assert.Empty(tool.Queries.OutsideNamed("shop.types.Kind"));
            Assert.Contains("\n1 reference(s) in 1 file(s): shop/ 1\nshop/keys.py\n", (await AskAsync(tool, """{"op":"node","symbol":"Kind"}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// A type is reached by what makes it and by what calls or reads a member it declares, whatever kind of type it is and however its constructor is
        /// written, if it is: its card counts them, <c>related</c> gives them by <c>callers</c> and its tests by <c>tests</c>, and <c>impact</c> reaches
        /// each, one answer with the others. Red where a type's callers are its calls alone, which no type has: its impact is then nothing.
        /// </summary>
        [Theory]
        [InlineData("Demo.Kinds.Plain", 2, "Uses.All", "KindsTests.APlain")]
        [InlineData("Demo.Kinds.Primary", 2, "Uses.All", "KindsTests.APrimary")]
        [InlineData("Demo.Kinds.Written", 2, "Uses.All", "KindsTests.AWritten")]
        [InlineData("Demo.Kinds.Money", 2, "Uses.All", "KindsTests.AMoney")]
        [InlineData("Demo.Kinds.Sums", 2, "Uses.All", "KindsTests.ASum")]
        [InlineData("Demo.Kinds.IRate", 2, "Uses.All", "KindsTests.ARate")]
        [InlineData("Demo.Kinds.Shade", 0, "Uses.All", "KindsTests.AShade")]
        [InlineData("shop.order.Order", 2, "make", "test_order")]
        [InlineData("shop.order.Sized", 2, "sized", "test_sized")]
        [InlineData("Shop.Bill", 1, "bill", null)]
        [InlineData("Shop.Paid", 1, "paid", null)]
        public async Task AType_IsReachedByWhatMakesItAndByWhatReachesItsMembers_InEveryAnswerAlike(string type, int callers, string by, string? test)
        {
            using var tree = await ByNamesAsync(
                "python",
                ("src/Kinds.cs", """
                    namespace Demo.Kinds;

                    public class Plain { public int Size() => 1; }

                    public class Primary(int size) { public int Size() => size; }

                    public class Written { public Written(int size) { Held = size; } public int Held { get; } }

                    public record Money(int Cents);

                    public static class Sums { public static int Of(int one) => one; }

                    public interface IRate { int Rate(); }

                    public class Flat : IRate { public int Rate() => 1; }

                    public enum Shade { Light, Dark }

                    public static class Uses
                    {
                        public static int All(IRate rate)
                            => new Plain().Size() + new Primary(1).Size() + new Written(2).Held + new Money(3).Cents + Sums.Of(4) + rate.Rate() + (int)Shade.Light;
                    }

                    """),
                ("tests/KindsTests.cs", """
                    using Demo.Kinds;

                    namespace Demo.Tests;

                    public class KindsTests
                    {
                        [Xunit.Fact] public void APlain() => Xunit.Assert.NotNull(new Plain());
                        [Xunit.Fact] public void APrimary() => Xunit.Assert.NotNull(new Primary(1));
                        [Xunit.Fact] public void AWritten() => Xunit.Assert.NotNull(new Written(1));
                        [Xunit.Fact] public void AMoney() => Xunit.Assert.NotNull(new Money(1));
                        [Xunit.Fact] public void ASum() => Xunit.Assert.Equal(1, Sums.Of(1));
                        [Xunit.Fact] public void ARate() => Xunit.Assert.Equal(1, ((IRate)new Flat()).Rate());
                        [Xunit.Fact] public void AShade() => Xunit.Assert.True(Shade.Dark > Shade.Light);
                    }

                    """),
                ("shop/__init__.py", string.Empty),
                ("shop/order.py", "class Order:\n    def total(self):\n        return 1\n\n\nclass Sized:\n    def __init__(self, size):\n        self.size = size\n\n\ndef make():\n    return Order().total()\n\n\ndef sized():\n    return Sized(1)\n"),
                ("tests/test_order.py", "from shop.order import Order, Sized\n\n\ndef test_order():\n    assert Order()\n\n\ndef test_sized():\n    assert Sized(2)\n"),
                ("php/Bill.php", "<?php\n\nnamespace Shop;\n\nclass Bill\n{\n    public function total(): int\n    {\n        return 1;\n    }\n}\n\nclass Paid\n{\n    public function __construct(private int $size)\n    {\n    }\n}\n\nfunction bill(): int\n{\n    return (new Bill())->total();\n}\n\nfunction paid(): Paid\n{\n    return new Paid(1);\n}\n"));
            await AssertReachedAsync(tree, type, callers, by, test);
        }

        /// <summary>
        /// The same of a class in JavaScript, which a TypeScript the project has installed binds: reached by what makes it, its constructor written or not. A machine that names no such TypeScript
        /// skips the row, and says so.
        /// </summary>
        [Theory]
        [InlineData("6", "Cart", "makeCart", "'makes a cart'")]
        [InlineData("6", "SizedCart", "makeSized", "'makes a sized one'")]
        [InlineData("7", "Cart", "makeCart", "'makes a cart'")]
        [InlineData("7", "SizedCart", "makeSized", "'makes a sized one'")]
        public async Task AClassInJavaScript_IsReachedByWhatMakesIt_InEveryAnswerAlike(string major, string type, string by, string test)
        {
            using var tree = await CodebaseGraphTree.CreateAsync();
            tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
            TypeScriptTrees.InstallIn(tree.Tree, major);
            tree.Exclude("node_modules/");
            tree.Write("package.json", """{ "name": "shop", "type": "module" }""");
            tree.Write("jsconfig.json", """{ "compilerOptions": { "module": "nodenext", "types": [] }, "include": ["web", "test"] }""");
            tree.Write("web/cart.js", "export class Cart {\n  total() {\n    return 1;\n  }\n}\n\nexport class SizedCart {\n  constructor(size) {\n    this.size = size;\n  }\n}\n\nexport function makeCart() {\n  return new Cart().total();\n}\n\nexport function makeSized() {\n  return new SizedCart(1);\n}\n");
            tree.Write("test/runner.d.ts", "declare function it(name: string, run: () => void): void;\n");
            tree.Write("test/cart.test.js", "import { Cart, SizedCart } from '../web/cart.js';\n\nit('makes a cart', () => { new Cart(); });\nit('makes a sized one', () => { new SizedCart(2); });\n");
            await tree.CommitAsync();
            await tree.SyncAsync();

            await AssertReachedAsync(tree, type, 2, by, test);
        }

        /// <summary>Holds that the type named <paramref name="type"/> has <paramref name="callers"/>, <paramref name="by"/> among them, and the test <paramref name="test"/>, in its card, among what is related to it and in its impact.</summary>
        private static async Task AssertReachedAsync(CodebaseGraphTree tree, string type, int callers, string by, string? test)
        {
            var queries = await QueriesAsync(tree);
            var tool = Tool(tree, queries);
            var card = CardOf(queries, type);

            async Task<string> Asked(string op, string? relation = null)
            {
                var input = new System.Text.Json.Nodes.JsonObject { ["op"] = op, ["symbol"] = card.Id };

                if (relation is not null)
                {
                    input["relation"] = relation;
                }

                return (await tool.RunAsync(input, CodebaseGraphTool.Operations(write: false, narrow: false), TestContext.Current.CancellationToken)).Text;
            }

            var called = await Asked("related", callers > 0 ? "callers" : "users");
            var impact = await Asked("impact");

            Assert.Equal(callers, card.Callers);
            Assert.Contains($" {by}", called, StringComparison.Ordinal);
            Assert.True(callers == 0 || called.Split('\n').Count(line => line.StartsWith("  ", StringComparison.Ordinal) && !line.StartsWith("    ", StringComparison.Ordinal)) == callers, called);
            Assert.Contains($" {by[(by.IndexOf('.', StringComparison.Ordinal) + 1)..]}(", impact, StringComparison.Ordinal);

            if (test is not null)
            {
                Assert.Contains($" {test}", called, StringComparison.Ordinal);

                // Impact gives the line that declares the test: a method's name, or the call that is given a title.
                Assert.Contains(test[0] == '\'' ? $"({test})" : $" {test[(test.IndexOf('.', StringComparison.Ordinal) + 1)..]}(", impact[impact.IndexOf("\ntests (", StringComparison.Ordinal)..], StringComparison.Ordinal);

                // A value read is no call: an enum has no test of its own, and what its change reaches tells it.
                Assert.True(callers == 0 || (await Asked("related", "tests")).Contains($" {test}", StringComparison.Ordinal), await Asked("related", "tests"));
            }
        }

        /// <summary>
        /// The members the compiler makes of a record read what it declares, and stand in no file: what reaches a property of one is told where it is written,
        /// one that reaches it through such a member among them, and never such a member, which has no line to read. Red where one is listed: a reference of no
        /// file is an entry of no text, which fails the whole answer.
        /// </summary>
        [Fact]
        public async Task WhatReachesARecordsProperty_IsToldWhereItIsWritten_NeverAMemberItsCompilerMakes()
        {
            using var tree = await TreeAsync(("src/Prices.cs", "namespace Demo.Prices;\n\npublic record Price(int Cents);\n\npublic static class Till\n{\n    public static int Read(Price price) => price.Cents;\n\n    public static bool Same(Price one, Price other) => one.Equals(other);\n}\n"));
            var queries = await QueriesAsync(tree);
            var tool = Tool(tree, queries);
            var cents = CardOf(queries, "Demo.Prices.Price.Cents");

            async Task<string> Asked(string rest) => (await AskAsync(tool, $$"""{"symbol":"{{cents.Handle}}",{{rest}}}""")).Text;

            var node = await Asked("\"op\":\"node\"");
            var users = await Asked("\"op\":\"related\",\"relation\":\"users\"");
            var callers = await Asked("\"op\":\"related\",\"relation\":\"callers\"");
            var impact = await Asked("\"op\":\"impact\"");
            var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Read `Price.Cents`.", _ => true)).Text;

            Assert.All([node, users], answer => Assert.Contains(" Till.Read\n    7 public static int Read(Price price) => price.Cents;", answer, StringComparison.Ordinal));
            Assert.All([node, callers], answer => Assert.Contains("    9 public static bool Same(Price one, Price other) => one.Equals(other);", answer, StringComparison.Ordinal));
            Assert.Contains(" Till.Same | through M:Demo.Prices.Price.Equals(Demo.Prices.Price)\n", callers, StringComparison.Ordinal);
            Assert.Contains(" int Read(Price price)", impact, StringComparison.Ordinal);
            Assert.Contains(" bool Same(Price one, Price other)", impact, StringComparison.Ordinal);
            Assert.All([node, users, callers, impact, pack], answer => Assert.DoesNotMatch("(?m)^ *([0-9]+: )?[0-9a-f]{6} generated ", answer));
        }

        /// <summary>
        /// A call that passes through a member only a generator's code declares to written code is told where that code is written, one hop off and further; and a
        /// member nothing written reaches, but such code calls, is said to be named by it, never to be used by nothing. Red where such a call is lost.
        /// </summary>
        [Fact]
        public async Task ACallThroughCodeAGeneratorMakes_IsToldWhereItIsWritten_AndOneThatEndsThereIsSaid()
        {
            using var tree = await TreeAsync(("src/Prices.cs", "namespace Demo.Prices;\n\npublic record Price(int Cents, int Tax);\n\npublic static class Till\n{\n    public static bool Same(Price one, Price other) => one.Equals(other);\n\n    public static bool Whole(Price one, Price other) => Same(one, other);\n}\n\npublic record Alone\n{\n    internal int Held { get; init; }\n}\n"));
            var tool = Tool(tree, await QueriesAsync(tree));

            var near = (await AskAsync(tool, """{"op":"related","symbol":"Demo.Prices.Price.Tax","relation":"callers"}""")).Text;
            var far = (await AskAsync(tool, """{"op":"related","symbol":"Demo.Prices.Price.Tax","relation":"callers","depth":2}""")).Text;
            var held = (await AskAsync(tool, """{"op":"node","symbol":"Demo.Prices.Alone.Held"}""")).Text;

            Assert.Contains(" Till.Same | through M:Demo.Prices.Price.Equals(Demo.Prices.Price)\n", near, StringComparison.Ordinal);
            Assert.Matches("(?m)^1: [0-9a-f]{6} member public static bool Same.* \\| through M:Demo\\.Prices\\.Price\\.Equals", far);
            Assert.Matches("(?m)^2: [0-9a-f]{6} member public static bool Whole", far);
            Assert.Contains("\nnamed only by code a generator or the compiler makes, in no file here: M:Demo.Prices.Alone.Equals(Demo.Prices.Alone), ", held, StringComparison.Ordinal);
        }

        /// <summary><c>impact</c> narrowed to a path walks the whole graph and gives what of it lies there; where nothing does, it says so of that path alone.</summary>
        [Fact]
        public async Task Impact_NarrowedToAPath_WalksEverywhere_AndGivesWhatLiesThere()
        {
            using var tree = await TreeAsync();
            var tool = Tool(tree, await QueriesAsync(tree));

            var tests = (await AskAsync(tool, """{"op":"impact","symbol":"Total","path":"tests"}""")).Text;
            var none = (await AskAsync(tool, """{"op":"impact","symbol":"Total","path":"docs"}""")).Text;

            Assert.Contains("\ntests (1):\n  1: 3ab07d ", tests, StringComparison.Ordinal);
            Assert.DoesNotContain("callers (", tests, StringComparison.Ordinal);
            Assert.EndsWith("\na change of 'Demo.Geometry.Total' reaches no other node the graph holds under docs/", none, StringComparison.Ordinal);
        }

        /// <summary>
        /// A type's card is counted in what its own members' edges are: as many types, each of as many members, each called by as many, take steps in proportion
        /// to those calls. Red where a type's count walks what every other type holds.
        /// </summary>
        [Fact]
        public void ATypesCallers_AreCountedInItsOwnMembersEdges()
            => LinearWork.Holds(size =>
            {
                var queries = AffectedTree.Bound(("src/A.cs", string.Concat(Enumerable.Range(0, size).Select(at =>
                    $"public static class T{at} {{ public static int A() => 1; public static int B() => 1; }}\npublic static class U{at} {{ public static int X() => T{at}.A(); public static int Y() => T{at}.A() + T{at}.B(); }}\n")))).Queries;

                return () => Assert.All(Enumerable.Range(0, size), at => Assert.Equal(2, queries.Card($"csharp:/Tree/T{at}").Callers));
            }, 40);

        /// <summary>
        /// A function Python itself gives is outside the repository too, by each call of it, at the top of a file as in a function; one a file declares
        /// for itself is that file's. Red where no call of one is kept.
        /// </summary>
        [Fact]
        public async Task APythonBuiltIn_IsGivenEachCallAtItsLine()
        {
            using var tree = await ByNamesAsync(
                "python",
                ("shop/keys.py", "print(\"begin\")\n\n\ndef held(value):\n    if hasattr(value, \"name\") or hasattr(value, \"key\"):\n        return repr(value)\n\n    return None\n"),
                ("shop/own.py", "def hasattr(value, name):\n    return False\n\n\ndef asks(value):\n    return hasattr(value, \"name\")\n"));
            var queries = await QueriesAsync(tree);
            var tool = Tool(tree, queries);

            // The file's own hasattr is a node; Python's is asked by its whole name.
            Assert.Contains("\n1 reference(s) in 1 file(s): shop/ 1\nshop/own.py\n", (await AskAsync(tool, """{"op":"node","symbol":"hasattr"}""")).Text, StringComparison.Ordinal);
            Assert.Matches("^callers of builtins\\.hasattr, outside the repository: 1 reference\\(s\\) in 1 file\\(s\\): shop/ 1\nshop/keys\\.py\n  [0-9a-f]{6} held\n    5 if hasattr\\(value, \"name\"\\) or hasattr\\(value, \"key\"\\):$", (await AskAsync(tool, """{"op":"related","symbol":"builtins.hasattr","relation":"callers"}""")).Text);
            Assert.StartsWith("builtins.repr, outside the repository: 1 reference(s)", (await AskAsync(tool, """{"op":"node","symbol":"repr"}""")).Text, StringComparison.Ordinal);
            Assert.Contains("\n    1 print(\"begin\")", (await AskAsync(tool, """{"op":"node","symbol":"print"}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// A method that extends a type of a library is asked by that type as code calls it, and answered by its own name; a method of the type itself is
        /// taken before one. Red where only the class that declares it names it.
        /// </summary>
        [Fact]
        public async Task AnExtensionMethodOutside_IsAskedByTheTypeItExtends()
        {
            using var tree = await TreeAsync(("src/Any.cs", "using System.Linq;\n\nnamespace Demo;\n\npublic static class Any\n{\n    public static bool Of(System.Collections.IEnumerable all) => all.Cast<int>().Any();\n}\n"));
            var tool = Tool(tree, await QueriesAsync(tree));

            Assert.StartsWith("System.Linq.Enumerable.Cast, outside the repository: 1 reference(s) in 1 file(s): src/ 1\nsrc/Any.cs\n", (await AskAsync(tool, """{"op":"node","symbol":"IEnumerable.Cast"}""")).Text, StringComparison.Ordinal);
            Assert.StartsWith("System.Linq.Enumerable.Any, outside the repository: 1 reference(s)", (await AskAsync(tool, """{"op":"node","symbol":"System.Collections.Generic.IEnumerable.Any"}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// <c>path</c> keeps the references of one file, or of the files under a directory, the count saying which; one that names nothing the view holds
        /// is said, and one that holds none of them too. Red where the count is of what was left out, or the directory's name begins another's.
        /// </summary>
        [Fact]
        public async Task APath_KeepsTheReferencesOfOneFileOrDirectory()
        {
            using var tree = await TreeAsync(("tests2/Other.cs", "namespace Demo.Tests;\n\npublic static class Other\n{\n    public static double Go() => Demo.Geometry.Total([]);\n}\n"));
            var tool = Tool(tree, await QueriesAsync(tree));

            Assert.StartsWith("callers of 'Demo.Geometry.Total': 3 reference(s) in 3 file(s): src/ 1, tests/ 1, tests2/ 1\nsrc/Geometry.cs\n", (await AskAsync(tool, """{"op":"related","symbol":"Total","relation":"callers"}""")).Text, StringComparison.Ordinal);
            Assert.Equal("callers of 'Demo.Geometry.Total': 1 reference(s) in 1 file(s) under tests/: tests/ 1\ntests/GeometryTests.cs\n  3ab07d GeometryTests.TotalAddsAreas\n    8 Assert.Equal(0, Demo.Geometry.Total([]));", (await AskAsync(tool, """{"op":"related","symbol":"Total","relation":"callers","path":"tests"}""")).Text);
            Assert.Contains("\n1 reference(s) in 1 file(s) in src/Geometry.cs: src/ 1\nsrc/Geometry.cs\n", (await AskAsync(tool, """{"op":"node","symbol":"Total","path":"src/Geometry.cs"}""")).Text, StringComparison.Ordinal);
            Assert.Equal("no node is callers of 'Demo.Geometry.Total' under docs/", (await AskAsync(tool, """{"op":"related","symbol":"Total","relation":"callers","path":"docs"}""")).Text);
            Assert.Equal("the view holds no file at 'nowhere', nor one under it", (await AskAsync(tool, """{"op":"related","symbol":"Total","relation":"callers","path":"nowhere"}""")).Text);
        }

        /// <summary>
        /// The references of a declaration, and of one outside the repository, are read in work linear in them: each edge into it once, each file's
        /// references once. Red where each reference is looked for among all of them.
        /// </summary>
        [Fact]
        public void TheReferencesOfADeclaration_AreReadInWorkLinearInThem()
        {
            LinearWork.Holds(
                size =>
                {
                    var queries = AffectedTree.Bound(
                        ("src/Core.cs", "public static class Core { public static int Go() => 1; }\n"),
                        ("src/Uses.cs", "public static partial class Uses\n{\n" + CSharpTrees.Each(size, at => $"    public static int M{at}() => Core.Go();\n") + "}\n")).Queries;
                    return () => Assert.Equal(size, queries.ReferencesTo("csharp:/Tree/Core.Go()", GraphRelations.Naming).Count);
                },
                10,
                "reading the references of a declaration");
            LinearWork.Holds(
                size =>
                {
                    var queries = AffectedTree.Bound(("src/Uses.cs", "public static partial class Uses\n{\n" + CSharpTrees.Each(size, at => $"    public static bool M{at}() => System.IO.File.Exists(\"{at}\");\n") + "}\n")).Queries;
                    return () => Assert.Equal(size, queries.ReferencesToOutside(Assert.Single(queries.OutsideNamed("File.Exists")), GraphRelations.Naming).Count);
                },
                10,
                "reading the references of a declaration outside the repository");
        }

        /// <summary>
        /// What two members name outside the repository joins neither to the other: asked of it or not, a change of one chooses the test that reaches it
        /// alone. Red where a reference to what is outside is an edge.
        /// </summary>
        [Fact]
        public void WhatIsNamedOutsideTheRepository_ChoosesNoTest()
        {
            var tree = AffectedTree.Bound(
                ("src/Env.cs", "public static class Env { public static bool Home() => System.IO.File.Exists(\"home\"); public static bool Other() => System.IO.File.Exists(\"other\"); }\n"),
                ("tests/EnvTests.cs", "using Xunit;\npublic class EnvTests { [Fact] public void Homes() => Env.Home(); [Fact] public void Others() => Env.Other(); [Fact] public void Asks() => System.IO.File.Exists(\"asked\"); }\n"));

            Assert.Equal(3, tree.Queries.ReferencesToOutside("System.IO.File.Exists", GraphRelations.Naming).Count);
            Assert.Equal(["csharp:/Tree/EnvTests.Homes()"], AffectedTree.Named(tree.Affected("src/Env.cs", "csharp:/Tree/Env.Home()").Tests));
        }
    }
}
