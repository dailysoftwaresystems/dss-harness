using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What a view answers of its files: what reads one and what one reads, by its own name or in a folder or a pattern, that
/// a set of files is gone through and never a node an answer names, and what a change of a file reaches.
/// </summary>
public sealed class CodebaseGraphFilesTests
{
    private const string One = "csharp:Reader.One()";
    private const string All = "csharp:Reader.All()";
    private const string Count = "csharp:Reader.Count()";
    private const string Set = "files:data/*.json";

    private static readonly AffectedTree Tree = AffectedTree.Of(
        ("data/a.json", "{}\n"),
        ("data/b.json", "{}\n"),
        ("data/c.txt", "c\n"),
        ("docs/guide.md", "# Guide\n\nSee [the data](../data/a.json).\n"),
        ("app/Reader.cs", """
            using System.IO;

            public static class Reader
            {
                public static string One() => File.ReadAllText("data/a.json");

                public static string[] All() => Directory.GetFiles("data", "*.json");

                public static int Count() => All().Length;
            }

            """));

    /// <summary>
    /// What reads a file is what names it and what reads a set it is in, and what a declaration reads is each file it names
    /// and each of its sets' - told by the files the tree holds now - and a file the tree holds no more is read by what
    /// read it by a set it was in.
    /// </summary>
    [Fact]
    public void WhatReadsAFile_NamesIt_OrReadsASetItIsIn()
    {
        Assert.Equal([$"{All} unique", $"{One} unique"], Read("file:data/a.json", GraphRelations.Readers));
        Assert.Equal([$"{All} unique"], Read("file:data/b.json", GraphRelations.Readers));
        Assert.Equal([$"{All} unique"], Read("file:data/gone.json", GraphRelations.Readers));
        Assert.Empty(Read("file:data/c.txt", GraphRelations.Readers));
        Assert.Empty(Read("file:data/in/a.json", GraphRelations.Readers));
        Assert.Empty(Read(All, GraphRelations.Readers));

        Assert.Equal(["file:data/a.json unique", "file:data/b.json unique"], Read(All, GraphRelations.Reads));
        Assert.Equal(["file:data/a.json unique"], Read(One, GraphRelations.Reads));
        Assert.Equal(["file:data/a.json unique", "file:data/b.json unique", "file:data/d.json unique"], Read(All, GraphRelations.Reads, Tree.With(("data/d.json", "{}\n"))));
        Assert.Equal(["file:data/b.json unique"], Read(All, GraphRelations.Reads, Tree.Without("data/a.json")));

        static string[] Read(string id, string relation, AffectedTree? tree = null)
            => [.. (tree ?? Tree).Queries.Steps(id, GraphRelations.Edges(relation)).Select(step => $"{step.To} {step.Confidence}")];
    }

    /// <summary>
    /// The files of a set a view of a tree linked in this run holds are found by the lookups of the join its link made - the
    /// places below the directory the set begins with - in as many steps however many other files the tree holds: trees of
    /// a hundred, two hundred and three hundred files besides two in the set; a view read back from the store, which keeps
    /// no join, finds the same.
    /// </summary>
    [Fact]
    public void TheFilesOfASet_AreFoundByTheJoinsLookups_InStepsHoweverManyFilesTheTreeHolds()
    {
        List<long> steps = [];

        foreach (var size in (int[])[100, 200, 300])
        {
            var tree = AffectedTree.Of(
            [
                ("data/a.json", "{}\n"),
                ("data/b.json", "{}\n"),
                ("app/Lister.cs", "using System.IO;\n\npublic static class Lister { public static string[] Listed() => Directory.GetFiles(\"data\", \"*.json\"); }\n"),
                .. Enumerable.Range(0, size).Select(at => ($"other/f{at}.txt", "f\n")),
            ]);
            var queries = tree.Joined;
            IReadOnlyList<string> files = [];

            steps.Add(DssHarness.Core.Work.Counted(() => files = queries.FilesOf(Set)));
            Assert.Equal(["data/a.json", "data/b.json"], files);
            Assert.Equal(["data/a.json", "data/b.json"], tree.Queries.FilesOf(Set));
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);
    }

    /// <summary>A file a project copies is in the sets of where its copy stands, and what reads one of those reads the file.</summary>
    [Fact]
    public void ACopiedFile_IsReadByWhatReadsWhereItsCopyStands()
    {
        var queries = AffectedTree.Of(
            ("app/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><None Include=\"../shared/s.txt\" Link=\"seen/s.txt\" CopyToOutputDirectory=\"Always\" /></ItemGroup></Project>\n"),
            ("app/Lister.cs", "using System.IO;\n\npublic static class Lister { public static string[] Listed() => Directory.GetFiles(\"seen\", \"*.txt\"); }\n"),
            ("shared/s.txt", "s\n")).Queries;

        Assert.Equal(["files:app/seen/*.txt"], queries.SetsHolding("shared/s.txt"));
        Assert.Equal(["shared/s.txt"], queries.FilesOf("files:app/seen/*.txt"));
        Assert.Equal(["csharp:Lister.Listed()"], queries.Steps("file:shared/s.txt", GraphRelations.Edges(GraphRelations.Readers)).Select(step => step.To));
    }

    /// <summary>
    /// A walk of many nodes takes a set as a node: reached from each file in it, as what holds the file, where something
    /// reads it by the kind followed, and gone on from to what reads it; and reached whole from what reads it.
    /// </summary>
    [Fact]
    public void AWalkOfManyNodes_GoesThroughASet_AsANode()
    {
        var readers = GraphRelations.Edges(GraphRelations.Readers);

        Assert.Equal([new GraphStep(Set, GraphSide.In, CodeEdgeKinds.Contains, CodeConfidences.Exact)], Tree.Queries.StepsBySet("file:data/b.json", readers));
        Assert.Equal([new GraphStep(All, GraphSide.In, CodeEdgeKinds.Reads, CodeConfidences.Unique)], Tree.Queries.StepsBySet(Set, readers));
        Assert.Equal([new GraphStep(Set, GraphSide.Out, CodeEdgeKinds.Reads, CodeConfidences.Unique)], Tree.Queries.StepsBySet(All, GraphRelations.Edges(GraphRelations.Reads)));
        Assert.Empty(Tree.Queries.StepsBySet("file:data/b.json", GraphRelations.Edges(GraphRelations.IncludedBy)));
        Assert.Empty(Tree.Queries.StepsBySet("file:data/b.json", GraphRelations.Edges(GraphRelations.Reads)));
    }

    /// <summary>
    /// A walk of one relation goes through a set once, whatever nodes come to it, as no hop of its own: of five thousand
    /// files that each read the directory they all stand in, what one reads and what reads it is told in work linear in
    /// them - each node walked from and each one reached a counted step (<see cref="LinearWork.Holds"/>).
    /// </summary>
    [Fact]
    public void AWalkOfOneRelation_GoesThroughASetOnce()
    {
        static void Told(int files)
        {
            var reads = new FileExtract([]) { Paths = [new ExtractPath(".", 1) { Beside = true, Within = "**" }] };
            var queries = AffectedTree.Of().With([.. Enumerable.Range(0, files).Select(at => ($"data/{at}.toy", reads))]).Queries;

            foreach (var relation in new[] { GraphRelations.Reads, GraphRelations.Readers })
            {
                Assert.Equal(files - 1, queries.Related("file:data/0.toy", relation, 3).Count);
            }
        }

        LinearWork.Holds(files => () => Told(files), 500, "a walk of one relation through a set");

        const int Files = 5_000;

        var reads = new FileExtract([]) { Paths = [new ExtractPath(".", 1) { Beside = true, Within = "**" }] };
        var queries = AffectedTree.Of().With([.. Enumerable.Range(0, Files).Select(at => ($"data/{at}.toy", reads))]).Queries;

        foreach (var relation in new[] { GraphRelations.Reads, GraphRelations.Readers })
        {
            var reached = queries.Related("file:data/0.toy", relation, 3);

            Assert.Equal(Files - 1, reached.Count);
            Assert.All(reached, one => Assert.Equal(1, one.Distance));
        }
    }

    /// <summary>A set of files is known by its own id, as what it holds, and is no node of the view: none an answer names, finds or counts.</summary>
    [Fact]
    public void ASet_IsNoNodeAnAnswerNames()
    {
        var queries = Tree.Queries;

        Assert.True(queries.IsSet(Set));
        Assert.False(queries.IsSet("file:data/a.json"));
        Assert.Equal((CodeNodeKinds.Files, "data/*.json"), (queries.KindOfNode(Set), queries.Card(Set).Name));
        Assert.Equal((CodeNodeKinds.File, CodeNodeKinds.Member, null), (queries.KindOfNode("file:data/a.json"), queries.KindOfNode(One), queries.KindOfNode("file:gone")));
        Assert.Equal(["data/a.json", "data/b.json"], queries.FilesOf(Set));
        Assert.Equal([Set], queries.SetsHolding("data/z.json"));

        Assert.False(queries.Holds(Set));
        Assert.DoesNotContain(Set, queries.Nodes);
        Assert.IsType<GraphResolve.NotFound>(queries.Resolve(Set));
        Assert.Equal([All], queries.Related("file:data/b.json", GraphRelations.Readers, 3).Select(reached => reached.Card.Id));
        Assert.Equal([Count], queries.Related(All, GraphRelations.Callers, 1).Select(reached => reached.Card.Id));
    }

    /// <summary>
    /// What reads a file and what imports it are its references, each of its relation; what it reads is a group of its edges.
    /// </summary>
    [Fact]
    public void ANodesEdges_GroupItsReadersAndWhatItReads()
    {
        var file = Tree.Queries.Edges("file:data/a.json");

        Assert.Equal([One, All], Tree.Queries.ReferencesTo("file:data/a.json", GraphRelations.Edges(GraphRelations.Readers)).Select(reference => reference.Holder.Id));
        Assert.Equal(["file:docs/guide.md"], Tree.Queries.ReferencesTo("file:data/a.json", GraphRelations.Edges(GraphRelations.IncludedBy)).Select(reference => reference.Holder.Id));
        Assert.Empty(file.Includes);
        Assert.Empty(file.Reads);
        Assert.Equal(["file:data/a.json", "file:data/b.json"], Tree.Queries.Edges(All).Reads.Select(edge => edge.Card.Id));
        Assert.Contains(("reads", file.Reads), file.Groups);
    }

    /// <summary>
    /// A change of a file reaches what reads it - through the set it is in, which is walked once and never asked whether
    /// it may be read - what imports it, and on from each as from any node; each edge is said as it stands.
    /// </summary>
    [Fact]
    public void AChangeOfAFile_ReachesWhatReadsIt_AndWhatImportsIt()
    {
        Assert.Equal(
            [$"{Set} holds it", $"{All} reads it", $"{Count} calls it"],
            Reached("file:data/b.json"));
        Assert.Equal(
            [$"{All} reads it", $"{Count} calls it", $"{One} reads it", "file:docs/guide.md imports it", $"{Set} holds it"],
            Reached("file:data/a.json").Order(StringComparer.Ordinal));

        static IEnumerable<string> Reached(string id) => CodebaseContextPack.Impact(Tree.Queries, [new GraphWalked(id, 1, 0, 0)], Listed)
            .Where(one => one.By is not null)
            .Select(one => $"{one.Id} {CodebaseContextPack.Phrase(one.By!, "it")}");

        static bool Listed(string id)
        {
            Assert.NotEqual(CodeNodeKinds.Files, Tree.Queries.Card(id).Kind);
            return true;
        }
    }

    /// <summary>The relations a project's and a set's edges are walked by, in an answer's words, each way.</summary>
    /// <param name="kind">The edge's kind.</param>
    /// <param name="side">The side it is followed from.</param>
    /// <param name="said">How it is said.</param>
    /// <param name="which">How it is said of the node named before it.</param>
    [Theory]
    [InlineData(CodeEdgeKinds.Reads, GraphSide.In, "reads x", "which reads x")]
    [InlineData(CodeEdgeKinds.Includes, GraphSide.In, "takes in x", "which takes in x")]
    [InlineData(CodeEdgeKinds.Contains, GraphSide.In, "holds x", "which holds x")]
    [InlineData(CodeEdgeKinds.Imports, GraphSide.In, "imports x", "which imports x")]
    [InlineData(CodeEdgeKinds.ProjectReference, GraphSide.In, "references x", "which references x")]
    [InlineData(CodeEdgeKinds.ProjectReference, GraphSide.Out, "referenced by x", "which is referenced by x")]
    public void AnEdge_IsSaidAsItStands(string kind, GraphSide side, string said, string which)
    {
        var step = new GraphStep("to", side, kind, CodeConfidences.Exact);

        Assert.Equal((said, which), (CodebaseContextPack.Phrase(step, "x"), CodebaseContextPack.Which(step, "x")));
    }

    /// <summary>
    /// A change's impact follows what tests, calls or makes, reads or writes and names a node, and the tests it affects are reached by the same
    /// relations with its other parts; and a file's are its readers and what imports it or takes it in.
    /// </summary>
    [Fact]
    public void TheRelationsOfAChange_AreItsImpacts_WithWhatTestsAreReachedBy()
    {
        Assert.Equal(
            [
                GraphRelations.Tests, GraphRelations.Callers, GraphRelations.Users, GraphRelations.References, GraphRelations.Overrides, GraphRelations.OverriddenBy, GraphRelations.Implementations,
                GraphRelations.Dispatchers, GraphRelations.Derived, GraphRelations.Readers, GraphRelations.IncludedBy,
            ],
            GraphRelations.Impact);
        Assert.Equal([.. GraphRelations.Impact, GraphRelations.Parts], GraphRelations.Affected);
        Assert.Equal([(GraphSide.In, CodeEdgeKinds.Reads)], GraphRelations.Edges(GraphRelations.Readers));
        Assert.Equal([(GraphSide.Out, CodeEdgeKinds.Reads)], GraphRelations.Edges(GraphRelations.Reads));
        Assert.Equal(
            [(GraphSide.In, CodeEdgeKinds.Imports), (GraphSide.In, CodeEdgeKinds.ProjectReference), (GraphSide.In, CodeEdgeKinds.Includes)],
            GraphRelations.Edges(GraphRelations.IncludedBy));
    }

    /// <summary>
    /// A pack made of a change lists what the change reaches through a file - one that imports the type, and what reads
    /// that one by a folder - and never the set of files between them.
    /// </summary>
    [Fact]
    public void APackOfAChange_ListsNoSetOfFiles()
    {
        var tree = AffectedTree.Of(
            ("src/Sizes.cs", "namespace App;\n\npublic static class Sizes\n{\n    public const int Wide = 1;\n}\n"),
            ("src/Uses.cs", "using static App.Sizes;\n\npublic class Uses\n{\n}\n"),
            ("tools/Lister.cs", "using System.IO;\n\npublic static class Lister\n{\n    public static string[] Listed() => Directory.GetFiles(\"src\", \"U*.cs\");\n}\n"));
        var changed = new CodeChangedNode("csharp:App.Sizes", CodeNodeKinds.Type, "App.Sizes", "src/Sizes.cs", 3, 6, CodeChanges.Changed, [], Parent: null);

        var pack = CodebaseContextPack.Make(
            tree.Queries,
            new ContextPackRequest(string.Empty, _ => true) { From = ContextPackFrom.Changes, Changes = new CodebaseGraphChanges(new string('a', 40), ["src/Sizes.cs"], [changed]) });

        Assert.True(tree.Queries.IsSet("files:src/U*.cs"));
        Assert.Equal(["csharp:App.Sizes", "file:src/Uses.cs", "csharp:Lister.Listed()"], pack.Nodes);
        Assert.DoesNotContain("| holds ", pack.Text, StringComparison.Ordinal);
    }
}
