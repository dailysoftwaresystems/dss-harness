using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What names a member at a site reaches it through each member it answers - one it overrides, an interface's member that
/// dispatches to it - as the code runs: its callers, users, references and tests are those of each such member too, each
/// said through it, in every answer that lists them and in its card's count; never by a name alone. And what its
/// language's resolver could not bind of it is said in an answer about it, with why.
/// </summary>
public sealed class CodebaseGraphAnsweredTests
{
    /// <summary>
    /// An implementation's callers are those of the interface's member it answers, each through it, a hop as its own are -
    /// in a <c>sites</c> answer too, which lists each caller its card counts, by the one rule of a hop.
    /// </summary>
    [Fact]
    public void TheCallersOfAnImplementation_AreThoseOfTheMemberItAnswers_EachThroughIt()
    {
        var queries = AffectedTree.Bound(
            ("src/Job.cs", "public interface IJob { void Run(); }\npublic sealed class Job : IJob { public void Run() { } }\npublic static class Jobs { public static IJob Make() => new Job(); }\n"),
            ("src/Runner.cs", "public sealed class Runner(IJob job) { public void Go() => job.Run(); }\n"),
            ("tests/RunnerTests.cs", "using Xunit;\npublic class RunnerTests { [Fact] public void Goes() => new Runner(Jobs.Make()).Go(); }\n")).Queries;

        Assert.Equal(["1: csharp:/Tree/Runner.Go() through IJob.Run", "2: csharp:/Tree/RunnerTests.Goes()"], Said(queries.Related("csharp:/Tree/Job.Run()", GraphRelations.Callers, 2)));
        Assert.Equal(["csharp:/Tree/Runner.Go() through IJob.Run"], Said(queries.Edges("csharp:/Tree/Job.Run()").Callers));
        Assert.Equal(1, queries.Card("csharp:/Tree/Job.Run()").Callers);
        Assert.Equal(["1: csharp:/Tree/Runner.Go()"], Said(queries.Related("csharp:/Tree/IJob.Run()", GraphRelations.Callers, 1)));
        Assert.Equal(["csharp:/Tree/Runner.Go() through IJob.Run"], Said(Assert.Single(queries.SitesOf(["csharp:/Tree/Job.Run()"]), group => group.How == GraphSiteHows.Calls).Edges));
    }

    /// <summary>
    /// A type of several constructors and initialized members says what each runs first once, of its initialization, and an answer goes through
    /// that: what an initializer calls is called by the member, and the member by each constructor, a hop each, counted so on its card and
    /// listed so by its sites; what a constructor calls is each member; and the way from a change to a test names no such node. Red where an answer
    /// shows it, or ends at it.
    /// </summary>
    [Fact]
    public void AnInitializedMembersCallers_AreItsTypesConstructors_ThroughItsInitialization()
    {
        var tree = AffectedTree.Bound(
            ("src/Core.cs", "public static class Core { public static int Do() => 1; public static int More() => 2; }\n"),
            ("src/Step.cs", "public class Step { private readonly int _one = Core.Do(); private readonly int _two = Core.More(); public Step(int size) { } public Step(string name) { } }\n"),
            ("tests/StepTests.cs", "using Xunit;\npublic class StepTests { [Fact] public void Makes() => new Step(1); }\n"));
        var queries = tree.Queries;
        string[] constructors = ["csharp:/Tree/Step.Step(int)", "csharp:/Tree/Step.Step(string)"];

        Assert.Equal(constructors.Select(constructor => $"1: {constructor}"), Said(queries.Related("csharp:/Tree/Step._one", GraphRelations.Callers, 1)));
        Assert.Equal(constructors, Said(queries.Edges("csharp:/Tree/Step._one").Callers).Order(StringComparer.Ordinal));
        Assert.Equal(2, queries.Card("csharp:/Tree/Step._one").Callers);
        Assert.Equal(["csharp:/Tree/Step._one", "csharp:/Tree/Step._two"], Said(queries.Edges(constructors[0]).Callees).Order(StringComparer.Ordinal));
        Assert.Equal(2, queries.Card(constructors[0]).Callees);
        Assert.DoesNotContain(queries.Related("csharp:/Tree/Core.Do()", GraphRelations.Callers, 3), reached => reached.Card.Kind == CodeNodeKinds.Generated);

        var affected = tree.Affected("src/Core.cs", "csharp:/Tree/Core.Do()");
        var way = affected.PathOf(Assert.Single(affected.Tests));
        Assert.Equal(["Core.Do changed", "Step._one calls Core.Do", "Step runs Step._one with it"], AffectedTree.Said(way).Take(3));
        Assert.DoesNotContain(way, step => CodeGraphGeneratedMember.Is(step.Id));
        Assert.DoesNotContain(affected.ReachedBy(Assert.Single(affected.Changes)), step => CodeGraphGeneratedMember.Is(step.Id));
    }

    /// <summary>
    /// A best-first walk goes through a type's initialization as an answer of one hop does: a change's impact reaches each constructor
    /// from the member it initializes, two hops from what the initializer calls and with the score its own call would carry, and the
    /// walk of a pack's task goes the other way from one constructor to each member and back up to the other. Neither is ever reached
    /// from the initialization. A walk of as many constructors as members, each side gone through once, is linear in the two. Red where the walk
    /// takes the initialization for a hop, halves a score at it, or leaves it by another side than it came.
    /// </summary>
    [Fact]
    public void AWalk_PassesOverATypesInitialization_NoHopOfItsOwn_NoScoreHalved()
    {
        const string Do = "csharp:/Tree/Core.Do()";
        const string One = "csharp:/Tree/Step._one";
        const string Sized = "csharp:/Tree/Step.Step(int)";
        const string Named = "csharp:/Tree/Step.Step(string)";
        var queries = AffectedTree.Bound(
            ("src/Core.cs", "public static class Core { public static int Do() => 1; public static int More() => 2; }\n"),
            ("src/Step.cs", "public class Step { private readonly int _one = Core.Do(); private readonly int _two = Core.More(); public Step(int size) { } public Step(string name) { } }\n")).Queries;

        Assert.Equal<(string, string?, int, double)>(
            [(Do, null, 0, 1), (One, Do, 1, 0.5), (Sized, One, 2, 0.125), (Named, One, 2, 0.125)],
            Listed(CodebaseContextPack.Impact(queries, [new GraphWalked(Do, 1, 0, 0)], _ => true)));
        Assert.Equal<(string, string?, int, double)>(
            [(Sized, null, 0, 1), (One, Sized, 1, 0.25), ("csharp:/Tree/Step._two", Sized, 1, 0.25), (Do, One, 2, 0.125), ("csharp:/Tree/Core.More()", "csharp:/Tree/Step._two", 2, 0.125), (Named, One, 2, 0.0625)],
            Listed(CodebaseContextPack.BestFirst(queries, [new GraphWalked(Sized, 1, 0, 0)], CodebaseContextPack.Walked, impact: false, _ => true)));

        LinearWork.Holds(
            size =>
            {
                var many = AffectedTree.Bound(
                    ("src/Core.cs", "public static class Core { public static int Do() => 1; }\n" + string.Concat(Enumerable.Range(0, size).Select(at => $"public sealed class P{at} {{ }}\n"))),
                    ("src/Many.cs", "public class Many\n{\n" + string.Concat(Enumerable.Range(0, size).Select(at => $"    private readonly int _f{at} = Core.Do();\n    public Many(P{at} given) {{ }}\n")) + "}\n")).Queries;

                return () => Assert.Equal(
                    (2 * size) + 1,
                    CodebaseContextPack.Impact(many, [new GraphWalked(Do, 1, 0, 0)], _ => true).Count(one => many.IsListed(one.Id)));
            },
            10,
            "a change's impact through the initialization of as many constructors as members");

        IReadOnlyList<(string, string?, int, double)> Listed(IEnumerable<GraphWalked> walked) => [.. walked.Where(one => queries.IsListed(one.Id)).Select(one => (one.Id, one.From, one.Hop, one.Score))];
    }

    /// <summary>
    /// What a generated type of several constructors is built on is said of its initialization, a class it inherits and an interface it
    /// implements, and a constructor names that by one edge: an answer of either kind goes through it alike, so each constructor's bases are both,
    /// the interface's implementations and the class's derived types are each constructor beside the type, and a change of either
    /// reaches each by the relation it is. Red where an answer leaves an initialization by the kind of the constructor's edge alone.
    /// </summary>
    [Fact]
    public void WhatAGeneratedTypeOfSeveralConstructorsIsBuiltOn_IsEachConstructors_InheritedAndImplementedAlike()
    {
        const string Kept = "csharp:/Tree/Kept";
        const string Plugin = "csharp:/Tree/IPlugin";
        var made = CodeGraphGeneratedMember.Of("Tree", "T:Made");
        string[] constructors = [CodeGraphGeneratedMember.Of("Tree", "M:Made.#ctor"), CodeGraphGeneratedMember.Of("Tree", "M:Made.#ctor(System.Int32)")];
        var queries = AffectedTree.Bound(
            ("src/Kept.cs", "public class Kept { public Kept() { } }\npublic interface IPlugin { }\n"),
            ("src/Made.g.cs", "// <auto-generated/>\npublic class Made : Kept, IPlugin { public Made() { } public Made(int size) { } }\n")).Queries;

        foreach (var constructor in constructors)
        {
            Assert.Equal([$"1: {Plugin}", $"1: {Kept}"], Said(queries.Related(constructor, GraphRelations.Bases, 1)));
            Assert.Equal([Kept, Plugin], Said(queries.Edges(constructor).Bases));
        }

        string[] all = [.. constructors, made];
        Assert.Equal(all.Select(one => $"1: {one}"), Said(queries.Related(Plugin, GraphRelations.Implementations, 1)));
        Assert.Equal(all, Said(queries.Edges(Plugin).Implementations));
        Assert.Equal(all.Select(one => $"1: {one}"), Said(queries.Related(Kept, GraphRelations.Derived, 1)));
        Assert.Equal(all, Said(queries.Edges(Kept).Derived));

        foreach (var (changed, kind) in new[] { (Plugin, CodeEdgeKinds.Implements), (Kept, CodeEdgeKinds.Inherits) })
        {
            Assert.Equal(
                all.Select(one => (one, (string?)changed, kind, 1)).Order(),
                CodebaseContextPack.Impact(queries, [new GraphWalked(changed, 1, 0, 0)], _ => true).Where(one => one.By is not null && queries.IsListed(one.Id)).Select(one => (one.Id, one.From, one.By!.Kind, one.Hop)).Order());
        }
    }

    /// <summary>
    /// The tool's <c>impact</c> and a step's context pack list a type's constructors as what calls the member they initialize, a path of theirs
    /// naming that member next, and never the initialization between. Red where either lists it, or says a constructor calls it.
    /// </summary>
    [Fact]
    public async Task TheToolsImpactAndAContextPack_NeverShowATypesInitialization()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Core.cs", "public static class Core { public static int Do() => 1; public static int More() => 2; }\n"),
            ("src/Step.cs", "public class Step { private readonly int _one = Core.Do(); private readonly int _two = Core.More(); public Step(int size) { } public Step(string name) { } }\n"));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var called = Card("Core.Do");
        var member = Card("Step._one");
        var constructors = queries.Related(member.Id, GraphRelations.Callers, 1).Select(reached => reached.Card).ToList();
        Assert.Equal(2, constructors.Count);

        var impact = (await CodebaseGraphToolTests.AskAsync(CodebaseGraphToolTests.Tool(tree, queries), """{"op":"impact","symbol":"Core.Do"}""")).Text;
        Assert.StartsWith(
            string.Join('\n',
            [
                GraphLines.Of(called),
                "callers (3):",
                $"  1: {GraphLines.Of(member)} | calls Do ({called.Handle})",
                .. constructors.Select(constructor => $"  2: {GraphLines.Of(constructor)} | calls _one ({member.Handle}), which calls Do ({called.Handle})"),
            ]),
            impact,
            StringComparison.Ordinal);
        Assert.DoesNotContain("#init", impact, StringComparison.Ordinal);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Change `Core.Do`.", _ => true));
        Assert.All(constructors, constructor => Assert.Equal($"{GraphLines.Of(constructor)} | calls _one", Assert.Single(pack.Lines, line => line.Id == constructor.Id).Text));
        Assert.DoesNotContain("#init", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(pack.Nodes, CodeGraphGeneratedMember.Is);

        GraphCard Card(string symbol) => Assert.IsType<GraphResolve.Found>(queries.Resolve(symbol)).Card;
    }

    /// <summary>A member of another type of the same name is no caller's and no reference's: only what answers the member the code names is reached through it.</summary>
    [Fact]
    public void AMemberOfAnotherTypeOfTheSameName_IsReachedByNothing()
    {
        var queries = AffectedTree.Bound(
            ("src/Pages.cs", "public interface IA { string A(); }\npublic class Pages : IA { public string A() => \"a\"; }\npublic class Other { public string A() => \"o\"; }\n"),
            ("src/Reader.cs", "public static class Reader { public static string Read(IA a) => a.A(); public static System.Func<string> Named(IA a) => a.A; }\n")).Queries;

        Assert.Empty(queries.Related("csharp:/Tree/Other.A()", GraphRelations.Callers, 1));
        Assert.Empty(queries.Related("csharp:/Tree/Other.A()", GraphRelations.References, 1));
        Assert.Empty(queries.Related("csharp:/Tree/Other.A()", GraphRelations.Users, 1));
        Assert.Equal(0, queries.Card("csharp:/Tree/Other.A()").Callers);
        Assert.Equal(["1: csharp:/Tree/Reader.Read(IA) through IA.A"], Said(queries.Related("csharp:/Tree/Pages.A()", GraphRelations.Callers, 1)));
    }

    /// <summary>
    /// An override is called through each member it overrides, however far up its bases: each caller said through the member it
    /// names - the <c>node</c> operation's after the override's own callers, a walk's by id.
    /// </summary>
    [Fact]
    public void AnOverride_IsCalledThroughEachMemberItOverrides()
    {
        var queries = AffectedTree.Bound(
            ("src/Shapes.cs", "public class Shape { public virtual int Area() => 0; }\npublic class Square : Shape { public override int Area() => 4; }\npublic sealed class Tile : Square { public override int Area() => 1; }\n"),
            ("src/Sizes.cs", "public static class Sizes { public static int Of(Shape shape) => shape.Area(); public static int OfSquare(Square square) => square.Area(); }\n")).Queries;

        Assert.Equal(["1: csharp:/Tree/Sizes.Of(Shape) through Shape.Area", "1: csharp:/Tree/Sizes.OfSquare(Square) through Square.Area"], Said(queries.Related("csharp:/Tree/Tile.Area()", GraphRelations.Callers, 1)));
        Assert.Equal(["csharp:/Tree/Sizes.OfSquare(Square)", "csharp:/Tree/Sizes.Of(Shape) through Shape.Area"], Said(queries.Edges("csharp:/Tree/Square.Area()").Callers));
        Assert.Equal(2, queries.Card("csharp:/Tree/Tile.Area()").Callers);
    }

    /// <summary>
    /// The tool says what each caller calls a member through, whatever the language whose resolver bound it: a <c>related</c>
    /// line and a <c>node</c> line end with it, a caller of the member itself with nothing.
    /// </summary>
    [Fact]
    public async Task TheTool_SaysWhatEachCallerCallsAMemberThrough()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([new ExtractEdge("toy:IRun.Go", "toy:Job.Go", CodeEdgeKinds.Dispatches, 2)]));
        tree.Write("src/run.toy", "class IRun\ndef Go\nclass Job\ndef Go\n");
        tree.Write("src/runner.toy", "class Runner\ndef Main\ncall IRun.Go\nclass Other\ndef Main\ncall Job.Go\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var tool = CodebaseGraphToolTests.Tool(tree, queries);

        var related = (await CodebaseGraphToolTests.AskAsync(tool, """{"op":"related","symbol":"Job.Go","relation":"callers"}""")).Text;
        var node = (await CodebaseGraphToolTests.AskAsync(tool, """{"op":"node","symbol":"Job.Go"}""")).Text.Split('\n');

        string Handle(string id) => queries.Card(id).Handle;

        Assert.Equal($"callers of 'Job.Go': 2 reference(s) in 1 file(s): src/ 2\nsrc/runner.toy\n  {Handle("toy:Runner.Main")} Runner.Main | through IRun.Go\n    3 call IRun.Go\n  {Handle("toy:Other.Main")} Other.Main\n    6 call Job.Go", related);
        Assert.Equal([GraphLines.Of(queries.Card("toy:Job.Go")), .. related[(related.IndexOf(": ", StringComparison.Ordinal) + 2)..].Split('\n')], node);
        Assert.Equal(2, queries.Card("toy:Job.Go").Callers);
    }

    /// <summary>
    /// The node operation's answer says what its resolver could not bind of the node: that no build binds its file, or that a
    /// build of it does not, with why; each place in its lines its resolver found in error, with the resolver's words, and each
    /// its reader could not bind, with the reader's; nothing of a place in another node's lines.
    /// </summary>
    [Fact]
    public void WhatAResolverCouldNotBindOfANode_IsSaidWithWhy()
    {
        static ExtractNode Member(string name, int line) => new($"toy:{name}", CodeNodeKinds.Member, name, name, line, line, name);

        var queries = AffectedTree.Of().With(
            ("src/loose.toy", new FileExtract([Member("Loose", 1), Member("Kept", 2)]) { Bound = true, Dynamic = [new ExtractDynamic(1, "no build of it names it", CodeGraphResolverMarks.Unbound)] }),
            ("src/wrong.toy", new FileExtract([Member("Wrong", 1), Member("Right", 3)]) { Bound = true, Dynamic = [new ExtractDynamic(1, "E1: the name 'Gone' does not exist", CodeGraphResolverMarks.InError), new ExtractDynamic(3, "a call through a pointer", "dyn-call")] }),
            ("src/part.toy", new FileExtract([Member("Part", 1), Member("Late", 2)]) { Bound = true, Dynamic = [new ExtractDynamic(1, "its build for old is not compiled: gone", CodeGraphResolverMarks.PartlyBound)] })).Queries;

        Assert.Equal(["src/loose.toy is bound by no build: no build of it names it"], queries.UnreadOf(queries.Card("toy:Kept")));
        Assert.Equal(["line 1: E1: the name 'Gone' does not exist"], queries.UnreadOf(queries.Card("toy:Wrong")));
        Assert.Equal(["line 3: a call through a pointer"], queries.UnreadOf(queries.Card("toy:Right")));
        Assert.Equal(["src/part.toy is bound in part: its build for old is not compiled: gone"], queries.UnreadOf(queries.Card("toy:Late")));
    }

    /// <summary>
    /// Members as many as their callers, each answering one member all those callers call: every card counts each caller
    /// through it, and a walk of two hops reaches them all, in work linear in them - the member answered gone through once.
    /// </summary>
    [Fact]
    public void ManyMembersAnsweringOne_AreCountedAndWalkedInWorkLinearInThem()
    {
        static ExtractNode Member(string name) => new($"toy:{name}", CodeNodeKinds.Member, name, name, 1, 1, name);

        LinearWork.Holds(
            size =>
            {
                var answering = Enumerable.Range(0, size).Select(at => $"J{at}").ToList();
                var callers = Enumerable.Range(0, size).Select(at => $"C{at}").ToList();
                var queries = AffectedTree.Of().With(
                    ("src/i.toy", new FileExtract([Member("I"), Member("X")]) { Bound = true }),
                    ("src/j.toy", new FileExtract([.. answering.Select(Member)])
                    {
                        Bound = true,
                        References = [.. answering.Select(name => new ExtractReference($"toy:{name}", CodeEdgeKinds.Calls, "X", 1) { Targets = ["toy:X"] })],
                        Edges = [.. answering.Select(name => new ExtractEdge("toy:I", $"toy:{name}", CodeEdgeKinds.Dispatches, 1))],
                    }),
                    ("src/c.toy", new FileExtract([.. callers.Select(Member)])
                    {
                        Bound = true,
                        References = [.. callers.Select(name => new ExtractReference($"toy:{name}", CodeEdgeKinds.Calls, "I", 1) { Targets = ["toy:I"] })],
                    })).Queries;

                return () =>
                {
                    Assert.Equal(2 * size, queries.Related("toy:X", GraphRelations.Callers, 2).Count);
                    Assert.All(answering, name => Assert.Equal(size, queries.Card($"toy:{name}").Callers));
                };
            },
            100);
    }

    /// <summary>Each node a walk reached, a line each: its distance, its id, and what it was reached through where it was.</summary>
    private static IReadOnlyList<string> Said(IEnumerable<GraphReached> reached)
        => [.. reached.Select(one => $"{one.Distance}: {one.Card.Id}{(one.Through is { } through ? $" through {through.Qualified}" : string.Empty)}")];

    /// <summary>Each edge of a group, a line each: the node it reaches, and what it reaches it through where it does.</summary>
    private static IReadOnlyList<string> Said(IEnumerable<GraphEdge> edges)
        => [.. edges.Select(edge => $"{edge.Card.Id}{(edge.Through is { } through ? $" through {through.Qualified}" : string.Empty)}")];
}
