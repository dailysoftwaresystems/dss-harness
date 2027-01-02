using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using Xunit;

namespace DssHarness.Tests;

/// <summary>What the <c>graph</c> tool answers of who uses names, in one question, and of the text of lines.</summary>
public sealed partial class CodebaseGraphToolTests
{
    private const string Rates = """
        namespace Demo.Rates;

        public interface IRate { int Of(int one); }

        public class Flat(int size) : IRate
        {
            public virtual int Of(int one) => one + size;

            public int Size => size;
        }

        public class Steep() : Flat(2)
        {
            public override int Of(int one) => one * 2;
        }

        public static class Rating
        {
            public static int Twice(this Flat flat) => 2;
        }

        """;

    private const string Till = """
        using System.Linq;

        namespace Demo.Rates;

        /// <summary>Takes a Flat.</summary>
        public static class Till
        {
            public static int Take(IRate rate) => rate.Of(1);

            public static Flat Make() => new Flat(3);

            public static int All(Flat[] flats)
            {
                return flats.Select(flat => flat.Size + flat.Twice()).Sum()
                    + flats[0].Size;
            }

            public static string Said() => "a Flat one";
        }

        """;

    private static readonly (string Path, string Text)[] Herd =
    [
        ("src/Herd.cs", "namespace Demo.Herds;\n\npublic class Herd { public int Zebus => 1; }\n\npublic class Pen\n{\n    public int All(Herd herd) => herd.Zebus;\n}\n"),
        ("docs/pen.txt", "Pen.Zebus is gone.\n"),
    ];

    /// <summary>The answers of <c>uses</c>.</summary>
    public sealed class Uses
    {
        /// <summary>
        /// A type is asked with its members, what extends it, and what stands for its members through an interface or an override: one answer, by file, with each line once, saying what it does; a lambda is the member it
        /// stands in, the name of a type whose member a line uses is not said beside that member, what the type itself declares is no use of it, and lines of a comment or a text are counted. Red where a use has to be asked by a second relation, or a line's code is given.
        /// </summary>
        [Fact]
        public async Task AType_IsAskedWithAllThatIsIts_InOneAnswerByFile()
        {
            using var tree = await TreeAsync(("src/Rates.cs", Rates), ("src/Till.cs", Till));
            var answer = (await AskAsync(Tool(tree, await QueriesAsync(tree)), """{"op":"uses","symbols":["Flat"]}""")).Text;

            Assert.Equal(
                """
                8 line(s) in 2 file(s)
                src/Rates.cs
                  Flat declared 5-10
                  Steep 12-15
                    12 inherits | public class Steep() : Flat(2)
                  Steep.Of 14
                    14 overrides .Of | public override int Of(int one) => one * 2;
                  Rating.Twice 19
                    19 names | public static int Twice(this Flat flat) => 2;
                src/Till.cs
                  Till.Take 8
                    8 calls IRate.Of | public static int Take(IRate rate) => rate.Of(1);
                  .Make 10
                    10 makes | public static Flat Make() => new Flat(3);
                  .All 12-16
                    12 names | public static int All(Flat[] flats)
                    14 calls Rating.Twice, reads .Size | return flats.Select(flat => flat.Size + flat.Twice()).Sum()
                    15 reads .Size | + flats[0].Size;
                2 line(s) hold the name in a comment or a text: Till.cs 2
                """,
                answer);
        }

        /// <summary>
        /// Several names are one question - a declaration, a name nothing here declares, a declaration outside the repository and a quoted text -, each use saying of which; one that is declared elsewhere than its
        /// uses says where in the head. Red where one name spoils the answer of the others.
        /// </summary>
        [Fact]
        public async Task SeveralNames_AreOneQuestion_EachUseSayingOfWhich()
        {
            using var tree = await TreeAsync(("src/Rates.cs", Rates), ("src/Till.cs", Till));
            var answer = (await AskAsync(Tool(tree, await QueriesAsync(tree)), """{"op":"uses","symbols":["Flat.Size","System.Linq.Enumerable.Sum","\"a Flat one\"","Nowhere.To"],"path":"src/Till.cs"}""")).Text;

            Assert.Equal(
                """
                3 line(s); declared: src/Rates.cs:9
                declared nowhere here, so searched as text: 'Nowhere.To'
                src/Till.cs
                  Till.All 12-16
                    14 System.Linq.Enumerable.Sum, reads Flat.Size | return flats.Select(flat => flat.Size + flat.Twice()).Sum()
                    15 reads .Size | + flats[0].Size;
                  .Said 18
                    18 "a Flat one" | public static string Said() => "a Flat one";
                """,
                answer);
        }

        /// <summary>
        /// A name nothing uses, and no line writes, is one short line; one a comment alone holds is counted; and one another declaration has is said to be another's. Red where none is given as though nothing could be missed, or
        /// takes more than a text search would to say it.
        /// </summary>
        [Fact]
        public async Task ANameNothingUses_IsSaidShort_AndWhatOnlyWritesItIsCounted()
        {
            using var tree = await TreeAsync(("src/Rates.cs", Rates), ("src/Till.cs", Till), ("src/Other.cs", "namespace Demo.Other;\n\n// Steep is not used here.\npublic class Flat { public int Size => 1; }\n"));
            var tool = Tool(tree, await QueriesAsync(tree));

            Assert.Equal("no use, and no line holds the name", (await AskAsync(tool, """{"op":"uses","symbols":["IRate"],"path":"src/Other.cs"}""")).Text);
            Assert.Equal("no use; declared: src/Rates.cs:12-15\n1 line(s) hold the name in a comment or a text: Other.cs 1", (await AskAsync(tool, """{"op":"uses","symbols":["Steep"],"path":"src/Other.cs"}""")).Text);
            Assert.EndsWith("\n1 line(s) name another declaration so called: Other.cs 1", (await AskAsync(tool, """{"op":"uses","symbols":["Demo.Rates.Flat.Size"]}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>Each declaration that carries the name asked is asked of, each use saying of which. Red where a name of two is no answer.</summary>
        [Fact]
        public async Task ANameOfSeveral_IsAskedOfEach()
        {
            using var tree = await TreeAsync(("src/Two.cs", "namespace Demo;\n\npublic class One { public int Same => 1; }\n\npublic class Two { public int Same => 2; }\n\npublic static class Both { public static int All(One one, Two two)\n    => one.Same\n    + two.Same; }\n"));

            Assert.Equal(
                "2 line(s)\nsrc/Two.cs\n  One.Same declared 3\n  Two.Same declared 5\n  Both.All 7-9\n    8 reads One.Same | => one.Same\n    9 reads Two.Same | + two.Same; }",
                (await AskAsync(Tool(tree, await QueriesAsync(tree)), """{"op":"uses","symbols":["Same"]}""")).Text);
        }

        /// <summary>
        /// A name nothing declares, written after another, is no wish for every line that holds its last name: the lines that hold both are given, the others counted, and a type that is there is said to be. Red where the
        /// last name alone is searched: twelve thousand lines were given for a type's <c>Of</c>.
        /// </summary>
        [Fact]
        public async Task ANameWrittenAfterAnother_ThatNothingDeclares_GivesTheLinesThatHoldBoth_AndCountsTheRest()
        {
            using var tree = await TreeAsync(Herd);
            var tool = Tool(tree, await QueriesAsync(tree));
            const string Rest = "2 more line(s) hold 'Zebus' without 'Pen': sites 'Zebus' gives them";
            const string Text = "'Pen.Zebus' is not a node the view holds: 'Pen' is, and outline gives its members\ntext: lines that hold 'Zebus' and 'Pen' (whole word, same case)\n  docs/pen.txt:1 Pen.Zebus is gone.\n" + Rest;

            Assert.Equal(Text, (await AskAsync(tool, """{"op":"node","symbol":"Pen.Zebus"}""")).Text);
            Assert.Equal(Text, (await AskAsync(tool, """{"op":"body","symbols":["Pen.Zebus"]}""")).Text);
            Assert.Equal(
                $"1 line(s)\ndeclared nowhere here, so searched as text: 'Pen.Zebus'\ndocs/pen.txt\n    1 | Pen.Zebus is gone.\n{Rest}",
                (await AskAsync(tool, """{"op":"uses","symbols":["Pen.Zebus"]}""")).Text);

            var sites = Flat((await AskAsync(tool, """{"op":"sites","data":"Pen.Zebus"}""")).Text);

            Assert.Contains("docs/pen.txt:1 a line holds it", sites);
            Assert.DoesNotContain(sites, line => line.StartsWith("src/", StringComparison.Ordinal));
            Assert.StartsWith("'Nowhere.Zebus' is not a node the view holds\ntext: no line holds 'Zebus' and 'Nowhere' (whole word, same case)\n3 more line(s) ", (await AskAsync(tool, """{"op":"node","symbol":"Nowhere.Zebus"}""")).Text, StringComparison.Ordinal);
        }

        /// <summary>Several names in one text, parted by a comma or a space, are those names. Red where they are looked up as one, which names nothing.</summary>
        [Theory]
        [InlineData("Herd.Zebus,Pen.All")]
        [InlineData("Herd.Zebus, Pen.All")]
        [InlineData("Herd.Zebus Pen.All")]
        public async Task NamesPartedInOneText_AreThoseNames(string written)
        {
            using var tree = await TreeAsync(Herd);
            var tool = Tool(tree, await QueriesAsync(tree));

            foreach (var op in new[] { "body", "uses" })
            {
                Assert.Equal((await AskAsync(tool, $$"""{"op":"{{op}}","symbols":["Herd.Zebus","Pen.All"]}""")).Text, (await AskAsync(tool, $$"""{"op":"{{op}}","symbols":["{{written}}"]}""")).Text);
            }

            Assert.Contains("\n7\t    public int All(Herd herd) => herd.Zebus;", (await AskAsync(tool, $$"""{"op":"body","symbols":["{{written}}"]}""")).Text, StringComparison.Ordinal);
        }

        private const string Shed = """
            namespace Demo.Shed;

            public class Runner
            {
                public void Started(string one) { }

                public void Started(string one, int two) { }
            }

            public class Desk
            {
                public bool Answer(int one) => Answer(one, 2);

                public bool Answer(int one, int two) => true;
            }

            public static class Checks
            {
                public static void Crosses(Runner runner, Desk desk)
                {
                    runner.Started("a");
                    runner.Started("b", 1);
                    desk.Answer(1);
                    runner.Started("c");
                }

                public static bool InALambda(Runner runner, Desk desk)
                {
                    runner.Started("a");
                    System.Func<bool> asks = () => desk.Answer(1, 2);
                    return asks();
                }

                public static void OnlyStarts(Runner runner) => runner.Started("a");

                public static void Through(Runner runner, Desk desk)
                {
                    runner.Started("a");
                    Helps(desk);
                }

                private static void Helps(Desk desk) => desk.Answer(1);

                public static void Further() => Through(new(), new());

                public static void Furthest() => Further();

                public static void OfCrosses() => Crosses(new(), new());

                public static void OverAnInterface(ICrosses one) => one.Go();
            }

            public interface ICrosses { void Go(); }

            public class Goes : ICrosses
            {
                public void Go() => Checks.OfCrosses();
            }

            """;

        /// <summary>A line that declares another of the name in a file nothing binds - a key of a configuration file - is said to be another declaration's, never a use there may be.</summary>
        [Fact]
        public async Task AKeyOfAConfigurationFileSoCalled_IsAnotherDeclaration_AndNoUseThereMayBe()
        {
            using var tree = await TreeAsync(
                ("src/Carts.cs", "namespace Demo.Carts;\n\npublic static class Cart\n{\n    public static int Fares() => 1;\n\n    public static int Twice() => Fares() * 2;\n}\n"),
                ("src/carts.json", "{\n  \"Fares\": 5\n}\n"));

            var said = (await AskAsync(Tool(tree, await QueriesAsync(tree)), """{"op":"uses","symbols":["Cart.Fares"]}""")).Text;

            Assert.Contains("1 line(s) name another declaration so called: carts.json 1", said, StringComparison.Ordinal);
            Assert.DoesNotContain("bound to nothing", said, StringComparison.Ordinal);
        }

        /// <summary>
        /// With <c>also</c> only the members that use one of each are given, every overload of a name one, a lambda's use its member's, each with its uses in the order of its lines; those that reach one only through what they call come after, with the way, and those that use one alone are counted.
        /// Red where an overload has to be asked for itself, where the order is lost, or where a member that uses one alone is given.
        /// </summary>
        [Fact]
        public async Task WithAlso_OnlyTheMembersThatUseEach_AreGiven_InTheOrderOfTheirLines()
        {
            using var tree = await TreeAsync(("src/Shed.cs", Shed));
            var tool = Tool(tree, await QueriesAsync(tree));

            Assert.Equal(
                """
                2 member(s) use Runner.Started and also Desk.Answer
                src/Shed.cs
                  Checks.Crosses 21 22 Started, 23 Answer, 24 Started
                  .InALambda 29 Started, 30 Answer
                2 more member(s) reach each through one member they call, after '>':
                src/Shed.cs
                  Checks.Through 38 Started, 39 > Helps
                  .OfCrosses 48 > Crosses
                2 more member(s) reach each through 2 members, one calling the next, after '>':
                src/Shed.cs
                  Checks.Further 44 > Through, 44 > Through > Helps
                  Goes.Go 57 > OfCrosses > Crosses
                1 more member(s) reach each through 3 members, one calling the next, after '>':
                src/Shed.cs
                  Checks.Furthest 46 > Further > Through, 46 > Further > Through > Helps
                not all of them themselves: 2 member(s) use Runner.Started, 2 member(s) use Desk.Answer
                not gone through: 1 call(s) of an interface's or a base's member one of these answers, as any other may answer it there: ICrosses.Go 1
                """,
                (await AskAsync(tool, """{"op":"uses","symbols":["Runner.Started"],"also":["Desk.Answer"]}""")).Text);
            Assert.Equal(
                "no member uses Runner.Started and also Desk.Answer and also Nowhere\ndeclared nowhere here, so searched as text: 'Nowhere'\nnot all of them themselves: 4 member(s) use Runner.Started, 4 member(s) use Desk.Answer, 0 member(s) use Nowhere\nnot gone through: 1 call(s) of an interface's or a base's member one of these answers, as any other may answer it there: ICrosses.Go 1",
                (await AskAsync(tool, """{"op":"uses","symbols":["Runner.Started"],"also":["Desk.Answer","Nowhere"]}""")).Text);
            Assert.Equal(
                "1 member(s) use Runner.Started and also \"c\"\nsrc/Shed.cs\n  Checks.Crosses 21 22 24 Started, 24 a line holds it \"c\"\n"
                    + "1 more member(s) reach each through one member they call, after '>':\nsrc/Shed.cs\n  Checks.OfCrosses 48 > Crosses\n"
                    + "1 more member(s) reach each through 2 members, one calling the next, after '>':\nsrc/Shed.cs\n  Goes.Go 57 > OfCrosses > Crosses\n"
                    + "not all of them themselves: 3 member(s) use Runner.Started, 0 member(s) use \"c\"\n"
                    + "not gone through: 1 call(s) of an interface's or a base's member one of these answers, as any other may answer it there: ICrosses.Go 1",
                (await AskAsync(tool, """{"op":"uses","symbols":["Runner.Started"],"also":["\"c\""],"path":"src/Shed.cs"}""")).Text);
            Assert.EndsWith("\n10 node(s) left out: in files your reads do not reach", (await AskAsync(Tool(tree, await QueriesAsync(tree), path => path != "src/Shed.cs"), """{"op":"uses","symbols":["Runner.Started"],"also":["Desk.Answer"]}""")).Text, StringComparison.Ordinal);
            Assert.StartsWith("op 'body' does not read also", CodebaseGraphTool.Misused(new() { ["op"] = "body", ["symbols"] = new System.Text.Json.Nodes.JsonArray("a"), ["also"] = new System.Text.Json.Nodes.JsonArray("b") }, GraphOp.Body), StringComparison.Ordinal);
            Assert.StartsWith("op 'uses' takes also with one or more names", CodebaseGraphTool.Misused(new() { ["op"] = "uses", ["symbols"] = new System.Text.Json.Nodes.JsonArray("a"), ["also"] = new System.Text.Json.Nodes.JsonArray() }, GraphOp.Uses), StringComparison.Ordinal);
        }

        /// <summary>An ask of no names is refused before anything is read.</summary>
        [Fact]
        public void UsesOfNothing_AreRefused()
            => Assert.StartsWith("op 'uses' needs symbols", CodebaseGraphTool.Misused(new() { ["op"] = "uses", ["symbols"] = new System.Text.Json.Nodes.JsonArray() }, GraphOp.Uses), StringComparison.Ordinal);

        /// <summary>A file the step's reads do not reach is not given: its uses are counted alone.</summary>
        [Fact]
        public async Task WhatTheReadsDoNotReach_IsCountedAlone()
        {
            using var tree = await TreeAsync(("src/Rates.cs", Rates), ("src/Till.cs", Till));
            var tool = Tool(tree, await QueriesAsync(tree), path => path != "src/Till.cs");
            var uses = (await AskAsync(tool, """{"op":"uses","symbols":["Flat"]}""")).Text;

            Assert.DoesNotContain("Till", uses, StringComparison.Ordinal);
            Assert.Contains("\n3 node(s) left out: in files your reads do not reach", uses, StringComparison.Ordinal);
        }

        /// <summary>The uses of a type are read in work linear in them, through its members. Red where each is looked for among all of them.</summary>
        [Fact]
        public void TheUsesOfAType_AreReadInWorkLinearInThem()
            => LinearWork.Holds(
                size =>
                {
                    var queries = AffectedTree.Bound(
                        ("src/Core.cs", "public static class Core\n{\n" + CSharpTrees.Each(size, at => $"    public static int G{at}() => 1;\n") + "}\n"),
                        ("src/Uses.cs", "public static partial class Uses\n{\n" + CSharpTrees.Each(size, at => $"    public static int M{at}() => Core.G{at}();\n") + "}\n")).Queries;
                    return () => Assert.Equal(size, queries.UsesOf(["csharp:/Tree/Core"]).Count);
                },
                10,
                "reading the uses of a type");
    }
}
