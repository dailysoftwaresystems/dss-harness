using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A graph's lookups read by place from their file (<see cref="GraphLookupsFile"/>), held to those made in the process
/// (<see cref="GraphLookupsHeld"/>) which it was written from: what an ask of a checkout's graph answers by either is the same.
/// </summary>
public sealed class GraphLookupsFileTests
{
    /// <summary>
    /// Over trees made at random of every kind of declaration, reference, literal and import, written whole, then changed at random one file at
    /// a time, each change linked again and written over the files before it, every question of the seam is answered alike by the two, in the same
    /// order, and never by falling back on the whole graph; and the files are never more than a few, however many the changes. Red where a table leaves a
    /// field out, a change leaves out what it moved elsewhere, or files are folded wrongly.
    /// </summary>
    [Fact]
    public void BothGivers_AnswerEveryQuestionAlike_OverTreesAndChangesMadeAtRandom()
    {
        using var kit = new Kit();
        var random = new Random(20_31);

        for (var round = 0; round < 10; round++)
        {
            var tree = RandomTree(random);
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var kept = kit.Write(tree, linked);
            Assert.Empty(kit.Differences(ViewOf(tree, linked), kept));

            for (var change = 0; change < 14; change++)
            {
                (tree, linked, kept) = kit.Changed(tree, linked, kept, Changed(random, tree));
                Assert.Empty(kit.Differences(ViewOf(tree, linked), kept));
                Assert.InRange(kept.Layers.Count, 1, 1 + (int)Math.Log2(kept.Layers.Sum(layer => layer.Tables.Bytes)));
            }
        }
    }

    /// <summary>
    /// Over trees made at random, written whole, then changed at random one file at a time with no link of the tree in hand - each change
    /// linked from the files alone (<see cref="LinkPatcher"/>), opened anew, and written over them - every question of the seam is answered as
    /// the whole link of the tree as it stands answers it, one change after another. Red where the files leave out what a later change is
    /// linked from, or a change writes less than it moved.
    /// </summary>
    [Theory]
    [InlineData(20_37)]
    [InlineData(61_103)]
    public void AChangeLinkedFromTheFilesAlone_IsTheGraphAsTheWholeLinkHasIt_OverTreesAndChangesMadeAtRandom(int seed)
    {
        using var kit = new Kit();
        var random = new Random(seed);
        var made = 0;

        for (var round = 0; round < 10; round++)
        {
            var tree = RandomTree(random);
            kit.Write(tree, CodeGraphLinker.Link(tree, TreeRoots.Any));

            for (var change = 0; change < 12; change++)
            {
                var after = Changed(random, tree);
                var linked = CodeGraphLinker.Link(after, TreeRoots.Any);
                var where = $"seed {seed}, round {round}, change {change}";

                if (kit.Patched(tree, after, linked, where) is not { } kept)
                {
                    kept = kit.Write(after, linked);
                    made--;
                }

                made++;
                Assert.True(kit.Differences(ViewOf(after, linked), kept).ToList() is [], $"{where}: {string.Join("; ", kit.Differences(ViewOf(after, linked), kept).Take(5))}");
                tree = after;
            }
        }

        Assert.True(made > 80, $"{made} of 120 changes were linked from the files alone");
    }

    /// <summary>Several changes linked and written at once - as a sync after many edits does - are the graph as the last of them left it: each owner and file any of them moved is written.</summary>
    [Fact]
    public void ChangesWrittenAtOnce_AreTheGraphAsTheLastLeftIt()
    {
        using var kit = new Kit();
        var random = new Random(7);

        for (var round = 0; round < 6; round++)
        {
            var first = RandomTree(random);
            var linked = CodeGraphLinker.Link(first, TreeRoots.Any);
            var kept = kit.Write(first, linked);
            var tree = first;

            for (var change = 0; change < 5; change++)
            {
                tree = Changed(random, tree);
            }

            (tree, linked, kept) = kit.Changed(first, linked, kept, tree);
            Assert.Empty(kit.Differences(ViewOf(tree, linked), kept));
        }
    }

    /// <summary>
    /// A byte of the file changed once it is open ends the reading of it, never the answer: every question is answered as the whole
    /// graph answers it, and why is told once. Red where a block is read unchecked, or the answer before it was half the file's.
    /// </summary>
    [Fact]
    public void AFileWithAWrongBlock_IsAnsweredAsTheWholeGraph_AndSaidOnce()
    {
        using var kit = new Kit();
        var tree = RandomTree(new Random(4));
        var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var view = ViewOf(tree, linked);
        kit.Write(tree, linked);
        var kept = kit.Opened();
        var file = kit.FileOf(Assert.Single(kept.Layers));
        var bytes = File.ReadAllBytes(file);

        for (var at = 0; at < bytes.Length / 2; at++)
        {
            bytes[at] ^= 0xFF;
        }

        File.WriteAllBytes(file, bytes);
        var held = new GraphLookupsHeld(view);
        var told = new List<string>();

        Assert.Empty(GraphLookupsAlike.Differences(held, new GraphLookupsFile(kept, view.Extract, () => held, told.Add), HandlesOf(view), view.Files.Keys));
        Assert.Contains("are not the block it names there", Assert.Single(told), StringComparison.Ordinal);
    }

    /// <summary>
    /// The card of one node reads the entries of its answer: of a graph sixteen times as large, a level of blocks more at most of each
    /// table it asks. Red where an ask goes through every file.
    /// </summary>
    [Fact]
    public void ACardOfOneNode_ReadsNoMore_HoweverManyFilesTheGraphHolds()
    {
        using var kit = new Kit();

        long Read(int files)
        {
            var tree = Typed(files);
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var view = ViewOf(tree, linked);
            kit.Write(tree, linked);
            var kept = kit.Opened();
            var opened = kept.Layers[0].Tables.BytesRead;

            Assert.Equal("Type0007", new CodebaseGraphQueries(view, new GraphLookupsFile(kept, view.Extract, () => throw new InvalidOperationException("the file does not read"), Assert.Fail)).Card("t:Type0007").Name);
            return kept.Layers[0].Tables.BytesRead - opened;
        }

        var (small, large) = (Read(200), Read(3_200));

        Assert.InRange(large, 1, 4 * small);
    }

    /// <summary>
    /// One edited comment, which moves the lines of its file's declarations and nothing else, writes that file's entries: as much in a graph of
    /// eight times the files, each of which names what the edited one declares. Red where an edge's line is written with what it reaches.
    /// </summary>
    [Fact]
    public void AMovedLine_WritesItsFilesOwnEntries_HoweverManyFilesNameIt()
    {
        using var kit = new Kit();

        long Written(int files)
        {
            var tree = Typed(files);
            var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
            var kept = kit.Write(tree, linked);
            var moved = tree.ToArray();
            moved[0] = moved[0] with { Extract = moved[0].Extract! with { Nodes = [.. moved[0].Extract!.Nodes.Select(node => node with { Start = node.Start + 1, End = node.End + 1 })] } };

            var (after, relinked, over) = kit.Changed(tree, linked, kept, moved);

            Assert.Empty(kit.Differences(ViewOf(after, relinked), over));
            Assert.Equal(2, over.Layers.Count);
            return over.Layers[1].Tables.Bytes;
        }

        var (small, large) = (Written(100), Written(800));

        Assert.InRange(large, 1, small + (small / 4));
    }

    /// <summary>
    /// A node's handle is told among every node as the graph stands: a node that comes whose id's hash begins as another's lengthens that one's handle
    /// too, and gone again gives it its short one back, though nothing of the other's file is written. Red where a handle is an entry of its node.
    /// </summary>
    [Fact]
    public void AHandle_IsToldAmongTheNodesAsTheyStand_SoAClashingNodeThatComesLengthensAnothers()
    {
        using var kit = new Kit();
        var clash = Enumerable.Range(0, 20_000).Select(at => $"t:N{at}")
            .GroupBy(id => FileContentHash.OfText(id)[..CodeGraphIds.HandleLength], StringComparer.Ordinal)
            .First(group => group.Count() > 1)
            .Take(2)
            .ToList();
        static CodeGraphFile Of(string path, string id) => new(path, "t", new FileExtract([new ExtractNode(id, CodeNodeKinds.Type, id[2..], id[2..], 1, 2, string.Empty)]));
        CodeGraphFile[] alone = [Of("a.t", clash[0])];
        var linked = CodeGraphLinker.Link(alone, TreeRoots.Any);
        var kept = kit.Write(alone, linked);

        Assert.Equal(CodeGraphIds.HandleLength, Handle(kept).Length);

        var (both, twoLinked, over) = kit.Changed(alone, linked, kept, [.. alone, Of("b.t", clash[1])]);
        Assert.Empty(kit.Differences(ViewOf(both, twoLinked), over));
        Assert.True(Handle(over).Length > CodeGraphIds.HandleLength, Handle(over));

        var (again, oneLinked, back) = kit.Changed(both, twoLinked, over, alone);
        Assert.Empty(kit.Differences(ViewOf(again, oneLinked), back));
        Assert.Equal(CodeGraphIds.HandleLength, Handle(back).Length);

        string Handle(GraphLookupsKept of) => new GraphLookupsFile(of, _ => null, () => throw new InvalidOperationException("the file does not read"), Assert.Fail).Symbol(clash[0])!.Handle;
    }

    /// <summary>
    /// What asks of every name reads the names themselves, never each name's node: as many steps where a name is as long as code's are as where it is
    /// short. Red where such a name is held by its digest, which each ask then reads its node, and those that contain it, to know.
    /// </summary>
    [Fact]
    public void AskingEveryName_ReadsNoNode_ThoughTheNamesAreLong()
    {
        using var kit = new Kit();

        long Steps(string within)
        {
            CodeGraphFile[] files = [new("a.t", "t", new FileExtract([.. Enumerable.Range(0, 50).Select(at => new ExtractNode($"t:{within}N{at}", CodeNodeKinds.Type, $"N{at}", $"{within}N{at}", at + 1, at + 1, string.Empty))]))];
            var kept = kit.Write(files, CodeGraphLinker.Link(files, TreeRoots.Any));
            var asked = new GraphLookupsFile(kept, _ => null, () => throw new InvalidOperationException("the file does not read"), Assert.Fail);

            return DssHarness.Core.Work.Counted(() => Assert.Empty(asked.Like(_ => false, _ => false)));
        }

        Assert.Equal(Steps("A."), Steps($"{new string('A', 150)}."));
    }

    /// <summary>
    /// A link lets go of what it keeps for one made again from it, though it is still held, and answers the same without it: what it
    /// kept is not held beside the lookups written of it. One asked to be made again from it links every file.
    /// </summary>
    [Fact]
    public void ALinkThatForgets_HoldsNothingOfWhatItWasMadeWith_AndAnswersTheSame()
    {
        var tree = Typed(40);
        var (linked, memory) = Forgotten(tree);

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        Assert.False(memory.IsAlive);

        var whole = CodeGraphLinker.Link(tree, TreeRoots.Any);
        Assert.Equal(whole.Edges, linked.Edges);
        Assert.NotEmpty(linked.Edges);
        Assert.Equal(whole.Owners, linked.Owners);
        Assert.All(whole.Owners, owner => Assert.Equal(whole.PartOf(owner)!.Edges, linked.PartOf(owner)!.Edges));
        Assert.Equal(whole.Edges, CodeGraphLinker.Relink(linked, tree, TreeRoots.Any).Edges);
    }

    /// <summary>A link of <paramref name="tree"/> that forgot, with what it kept as the collector sees it: made apart, so no local of the asker's holds it.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (CodeGraphLinked Linked, WeakReference Memory) Forgotten(CodeGraphFile[] tree)
    {
        var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var memory = new WeakReference(linked.Memory);
        linked.Forget();
        return (linked, memory);
    }

    /// <summary>
    /// What a change took out is none there, though a file of the change lies over the one that still holds it and says so: a file gone has no number
    /// and names nothing, a word no name holds any more weighs as one none did, and the file put back is written over them. Red where an entry that says
    /// gone is read as one of no bytes, or a count come to nothing is kept as one.
    /// </summary>
    [Fact]
    public void WhatAChangeTookOut_IsNone_ThoughTheFileBeneathStillHoldsIt()
    {
        using var kit = new Kit();
        var tree = Typed(400);
        var zebra = new CodeGraphFile("zebra.t", "t", new FileExtract([new ExtractNode("t:Zebra", CodeNodeKinds.Type, "Zebra", "Zebra", 1, 1, string.Empty)]));
        CodeGraphFile[] whole = [.. tree, zebra];
        var linked = CodeGraphLinker.Link(whole, TreeRoots.Any);
        var kept = kit.Write(whole, linked);

        var (without, relinked, over) = kit.Changed(whole, linked, kept, tree);
        Gone(over);
        Assert.Empty(kit.Differences(ViewOf(without, relinked), over));

        var (with, back, put) = kit.Changed(without, relinked, over, whole);
        Assert.Empty(kit.Differences(ViewOf(with, back), put));

        // A word that came and went, folded into one file of both changes.
        var quagga = zebra with { Path = "quagga.t", Extract = new FileExtract([new ExtractNode("t:Quagga", CodeNodeKinds.Type, "Quagga", "Quagga", 1, 1, string.Empty)]) };
        var (more, moreLinked, come) = kit.Changed(with, back, put, [.. whole, quagga]);
        var (less, lessLinked, went) = kit.Changed(more, moreLinked, come, whole);
        Assert.Equal(1.0, Asked(went).WeightOf("quagga"));
        Assert.Empty(kit.Differences(ViewOf(less, lessLinked), went));

        static GraphLookupsFile Asked(GraphLookupsKept of) => new(of, _ => null, () => throw new InvalidOperationException("the file does not read"), Assert.Fail);

        static void Gone(GraphLookupsKept of)
        {
            Assert.True(of.Layers.Count > 1);
            var asked = Asked(of);
            Assert.Null(asked.FileNumberOf("zebra.t"));
            Assert.Null(asked.NodeOf("t:Zebra"));
            Assert.Empty(asked.OutsideIn("zebra.t"));
            Assert.Empty(asked.MarksIn("zebra.t"));
            Assert.Empty(asked.NamesIn("zebra.t"));
            Assert.Null(asked.Said("zebra.t"));
            Assert.Equal(1.0, asked.WeightOf("zebra"));
        }
    }

    /// <summary>
    /// A name code no build compiles writes finds each file whose code does, by path, apart from those that name it in code a build compiles, and makes no edge; after a change it finds
    /// those that do then, the names gone from a file finding it no more, and one of a file gone none. Red where a name that went is left, or it is held with the references.
    /// </summary>
    [Fact]
    public void ANameOfCodeNoBuildCompiles_FindsTheFilesThatLeaveItOut_AsTheTreeStands()
    {
        using var kit = new Kit();
        CodeGraphFile Leaving(string path, params string[] names) => new(path, "t", new FileExtract([new ExtractNode($"t:{path}", CodeNodeKinds.Type, path, path, 1, 1, string.Empty)]) { LeftOut = names.Length == 0 ? null : names });

        // Beside a graph large enough that a change lies over it.
        CodeGraphFile[] typed = Typed(400);
        CodeGraphFile[] tree = [.. typed, Leaving("a.t", "Old", "Type0000"), Leaving("b.t", "Old"), Leaving("c.t")];
        var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var kept = kit.Write(tree, linked);

        Assert.Equal(("a.t b.t", "a.t", string.Empty), (Of("Old"), Of("Type0000"), Of("c.t")));
        Assert.DoesNotContain("a.t", Asked().FilesNaming("Type0000"));
        Assert.DoesNotContain(linked.Edges, edge => edge.From is "t:a.t" or "f:a.t" && edge.To == "t:Type0000");
        Assert.Empty(kit.Differences(ViewOf(tree, linked), kept));

        var (after, relinked, over) = kit.Changed(tree, linked, kept, [.. typed, Leaving("a.t", "Type0000"), Leaving("c.t", "New", "Old")]);
        kept = over;

        Assert.True(over.Layers.Count > 1);
        Assert.Equal(("c.t", "a.t", "c.t"), (Of("Old"), Of("Type0000"), Of("New")));
        Assert.Empty(kit.Differences(ViewOf(after, relinked), over));

        string Of(string name) => string.Join(' ', Asked().FilesLeavingOut(name));

        GraphLookupsFile Asked() => new(kept, _ => null, () => throw new InvalidOperationException("the file does not read"), Assert.Fail);
    }

    /// <summary>
    /// The files whose extracts hold what a question of the whole tree looks for are kept with the graph, each kind of it by the files that
    /// hold it and by no other, as the tree stands after each change of it. Red where one is left out - a question then answers less - or a file
    /// that holds none of it any more is still named.
    /// </summary>
    [Fact]
    public void WhatAQuestionOfTheWholeTreeLooksFor_IsKeptByTheFilesThatHoldIt()
    {
        using var kit = new Kit();
        static ExtractNode Node(string id, string kind) => new($"t:{id}", kind, id, id, 1, 1, string.Empty);
        static CodeGraphFile Of(string path, FileExtract extract) => new(path, "t", extract);
        CodeGraphFile[] tree =
        [
            Of("plain.t", new([Node("Plain", CodeNodeKinds.Type)])),
            Of("listed.t", new([Node("Listed", CodeNodeKinds.Member) with { Test = true, Listed = new ExtractTest(["frame"]) }])),
            Of("held.t", new([Node("Held", CodeNodeKinds.Member) with { Test = true, WithHolder = true }])),
            Of("around.t", new([Node("Around", CodeNodeKinds.Member) with { WithHolder = true }])),
            Of("unbound.t", new([Node("Unbound", CodeNodeKinds.Type)]) { Dynamic = [new ExtractDynamic(1, "no build", CodeGraphResolverMarks.Unbound)] }),
            Of("lacking.t", new FileExtract([Node("Lacking", CodeNodeKinds.Type)]).UnboundBy(new ExtractLack("t", "its tool is not here"))),
            Of("says.props", new([]) { SaysOfCode = true }),
            Of("partly.t", new([]) { Bound = true, Dynamic = [new ExtractDynamic(1, "its build is compiled without a part", CodeGraphResolverMarks.PartlyBound)] }),
            Of("unseen.props", new([]) { ProjectsUnseen = true }),
            Of("own.csproj", new([Node("Own", CodeNodeKinds.Project)]) { Built = new ExtractBuilt("t", [], []) }),
            Of("entry.t", new([Node("Entry", CodeNodeKinds.Member) with { Entry = true }])
            {
                Bound = true,
                References =
                [
                    new ExtractReference("t:Entry", CodeEdgeKinds.Instantiates, "Plain", 1) { Targets = ["t:Plain"] },
                    new ExtractReference("t:Entry", CodeEdgeKinds.References, "Plain", 1) { Targets = ["t:Plain"], MakesNone = true },
                    new ExtractReference("t:Entry", CodeEdgeKinds.References, "Unbound", 1) { Targets = ["t:Unbound"] },
                    new ExtractReference("t:Entry", CodeEdgeKinds.Calls, "Held", 1) { Targets = ["t:Held"] },
                ],
                Edges =
                [
                    new ExtractEdge("t:Entry", "t:Listed", CodeEdgeKinds.Calls, 1) { Initializes = true },
                    new ExtractEdge("t:Entry", "t:Held", CodeEdgeKinds.Calls, 1) { Initializes = true },
                ],
            }),
            Of("analyzed.props", new([]) { Analyzers = [new ExtractAnalyzer(CodeAnalyzerKinds.Analyzer, "gen.dll")] }),
        ];
        var linked = CodeGraphLinker.Link(tree, TreeRoots.Any);
        var kept = kit.Write(tree, linked);

        Assert.Empty(kit.Differences(ViewOf(tree, linked), kept));
        Assert.Equal(
            ["OwnCode: own.csproj", "Tests: held.t, listed.t", "Unbound: lacking.t, unbound.t", "SaysOfCode: says.props", "Generators: analyzed.props, own.csproj", "Entries: entry.t", "Lacking: lacking.t", "ProjectsUnseen: unseen.props", "PartlyBound: partly.t"],
            Said(kept));

        // What the walk asks of each edge of a node's, of its file alone: a maker that says no constructor, a type named to be used, an initializer run and nothing else.
        var unsaid = LinkKeptFile.Open(kept).Unsaid("entry.t");
        Assert.Equal([("t:Entry", "t:Plain")], unsaid.Makes);
        Assert.Equal([("t:Entry", "t:Unbound")], unsaid.Names);
        Assert.Equal([("t:Entry", "t:Listed")], unsaid.Runs);
        Assert.True(LinkKeptFile.Open(kept).Unsaid("plain.t").IsNone);

        // Each file's extract gives up what it held but one, which alone is named then; a file comes that holds it.
        CodeGraphFile[] after = [.. tree.Where(file => file.Path != "says.props").Select(file => file.Path == "listed.t" ? file : Of(file.Path, new([Node(file.Path, CodeNodeKinds.Type)]))), Of("new.t", new([]) { SaysOfCode = true })];
        (_, linked, kept) = kit.Changed(tree, linked, kept, after);

        Assert.Empty(kit.Differences(ViewOf(after, linked), kept));
        Assert.Equal(["OwnCode: ", "Tests: listed.t", "Unbound: ", "SaysOfCode: new.t", "Generators: ", "Entries: ", "Lacking: ", "ProjectsUnseen: ", "PartlyBound: "], Said(kept));
        Assert.True(LinkKeptFile.Open(kept).Unsaid("entry.t").IsNone);

        static IReadOnlyList<string> Said(GraphLookupsKept kept)
        {
            var read = LinkKeptFile.Open(kept);
            return [.. Enum.GetValues<GraphFileAnswers>().Where(asked => asked != GraphFileAnswers.None).Select(asked => $"{asked}: {string.Join(", ", asked == GraphFileAnswers.Generators ? read.Generating() : read.Answering(asked))}")];
        }
    }

    /// <summary>
    /// What is asked of each edge that names a type - whether it makes one - looks at the files that say what the code it is from reaches, and at no project: over as
    /// many projects as such code the work is linear in them, each file looked at a counted step. Each names it only as the type of a declaration, so every file
    /// asked is looked at. Red where each edge is looked for in every project's own code.
    /// </summary>
    [Fact]
    public void WhatIsAskedOfAllThatNamesAType_LooksAtNoOtherProjectsCode_InWorkLinearInBoth()
        => LinearWork.HoldsAtAnyWidth(
            size =>
            {
                CodeGraphFile[] tree =
                [
                    new("type.t", "t", new([new ExtractNode("t:Made", CodeNodeKinds.Type, "Made", "Made", 1, 1, string.Empty)]) { Bound = true }),
                    .. Enumerable.Range(0, size).Select(at => new CodeGraphFile($"{at}/names.t", "t", new([new ExtractNode($"t:Names{at}", CodeNodeKinds.Type, $"Names{at}", $"Names{at}", 1, 1, string.Empty)])
                    {
                        Bound = true,
                        References = [new ExtractReference($"t:Names{at}", CodeEdgeKinds.References, "Made", 1) { Targets = ["t:Made"], MakesNone = true }],
                    })),
                    .. Enumerable.Range(0, size).Select(at => new CodeGraphFile($"{at}/own.csproj", "t", new([new ExtractNode($"t:Own{at}", CodeNodeKinds.Project, $"Own{at}", $"Own{at}", 1, 1, string.Empty)]) { Built = new ExtractBuilt("t", [], []) })),
                ];
                var view = new CodebaseGraphQueries(ViewOf(tree, CodeGraphLinker.Link(tree, TreeRoots.Any)));
                return () => CodebaseAffected.Of(view, [new GraphAffecting("type.t") { Id = "t:Made", Part = GraphAffecting.Making }], []);
            },
            "what names a type and the projects beside it");

    private static CodeGraphFile[] RandomTree(Random random) => [.. Enumerable.Range(0, 9).Select(_ => CodeGraphLinkerTests.RandomFile(random)).DistinctBy(file => file.Path)];

    /// <summary><paramref name="tree"/> with one change made at random, each file's declarations ones a record can hold: each inside one of its own file, and none, through others, inside itself.</summary>
    private static CodeGraphFile[] Changed(Random random, CodeGraphFile[] tree)
    {
        while (true)
        {
            var after = CodeGraphLinkerTests.Changed(random, tree);

            if (after.All(file => file.Extract is not { } extract || Recorded(extract.Nodes)))
            {
                return after;
            }
        }

        static bool Recorded(IReadOnlyList<ExtractNode> nodes)
        {
            var parents = nodes.DistinctBy(node => node.Id).ToDictionary(node => node.Id, node => node.Parent);
            return nodes.All(node =>
            {
                var at = node.Parent;

                for (var left = nodes.Count; at is not null && left > 0; left--)
                {
                    if (!parents.TryGetValue(at, out at))
                    {
                        return false;
                    }
                }

                return at is null;
            });
        }
    }

    /// <summary>A tree of <paramref name="files"/> files, each of one type with a summary of its own, every one but the first naming the first's.</summary>
    private static CodeGraphFile[] Typed(int files) => [.. Enumerable.Range(0, files).Select(at => new CodeGraphFile($"f{at:D4}.t", "t", new FileExtract(
        [new ExtractNode($"t:Type{at:D4}", CodeNodeKinds.Type, $"Type{at:D4}", $"Type{at:D4}", 2, 9, string.Empty) { Summary = string.Join(' ', Enumerable.Range(0, 40).Select(word => $"word{(char)('a' + ((at + word) % 26))}")) }])
        {
            References = at == 0 ? [] : [new ExtractReference($"t:Type{at:D4}", CodeEdgeKinds.References, "Type0000", 5)],
        }))];

    private static IEnumerable<string> Moved(IReadOnlyList<CodeGraphFile> before, IReadOnlyList<CodeGraphFile> after)
        => before.Except(after, ReferenceEqualityComparer.Instance).Concat(after.Except(before, ReferenceEqualityComparer.Instance)).Cast<CodeGraphFile>().Select(file => file.Path).Distinct(StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, string> HandlesOf(CodebaseGraphRead view) => view.Symbols.Nodes.ToDictionary(node => node.Id, node => node.Handle, StringComparer.Ordinal);

    private static CodebaseGraphRead ViewOf(IReadOnlyList<CodeGraphFile> files, CodeGraphLinked linked)
    {
        var symbols = CodeGraphSymbolsFile.Of(linked, Blob);
        var entries = EntriesOf(files);

        return new CodebaseGraphRead("base", TreeRoots.Any, null, entries, null, files.Where(file => file.Extract is not null).ToDictionary(file => file.Path, file => file.Extract!, StringComparer.Ordinal), () => symbols, (_, _, _) => null, linked.Join);
    }

    private static Dictionary<string, CodeGraphFileEntry> EntriesOf(IReadOnlyList<CodeGraphFile> files) => files.ToDictionary(
        file => file.Path,
        file => new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 1) { Language = file.Language, Lines = 1, Extract = file.Extract is null ? null : CodeGraphIds.ExtractName(Blob, file.Path, file.Language ?? "t", 1) },
        StringComparer.Ordinal);

    private const string Blob = "0000000000000000000000000000000000000000";

    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly IFileSystem _files = new HarnessFactory().FileSystem;
        private GraphLookupsKept? _written;
        private CodeGraphLinked? _linked;
        private IReadOnlyDictionary<string, int>? _schemes;

        public string FileOf(GraphLookupsLayer layer) => _temp.Combine(layer.Name!);

        public GraphLookupsKept Write(IReadOnlyList<CodeGraphFile> tree, CodeGraphLinked linked)
        {
            (_schemes, _linked) = (linked.Schemes, linked);
            return _written = Assert.IsType<GraphLookupsKept>(new GraphLookupsWriter(GraphLookupsSource.Of(linked, EntriesOf(tree), tree.ToDictionary(file => file.Path, StringComparer.Ordinal), CSharpGenerators.Tells), beneath: null).Write(
                _files,
                _temp.Path,
                counted => new(Blob, CodeGraphLinker.Revision, null, null, counted.Nodes, 0, [], [], counted.Names, counted.NextNode, counted.NextFile),
                TestContext.Current.CancellationToken));
        }

        /// <summary>What was written last with the change to <paramref name="after"/> linked from it alone, held to count what <paramref name="linked"/>, the whole link, does; null where only that tells.</summary>
        public GraphLookupsKept? Patched(IReadOnlyList<CodeGraphFile> before, IReadOnlyList<CodeGraphFile> after, CodeGraphLinked linked, string where)
        {
            var over = LinkKeptFile.Open(Opened());
            var (was, now) = (before.ToDictionary(file => file.Path, StringComparer.Ordinal), after.ToDictionary(file => file.Path, StringComparer.Ordinal));
            var moved = Moved(before, after).ToList();

            if (LinkPatcher.Make(new LinkKeptFile(over), TreeOf(was), TreeOf(now), moved, keyNaming: null, TestContext.Current.CancellationToken) is not { } patch)
            {
                return null;
            }

            var schemes = Counts(_schemes!, patch.Schemes);
            Assert.True(linked.Schemes!.OrderBy(count => count.Key, StringComparer.Ordinal).SequenceEqual(schemes.OrderBy(count => count.Key, StringComparer.Ordinal)), $"{where}: the nodes of each scheme");
            _schemes = schemes;

            return _written = Assert.IsType<GraphLookupsKept>(new GraphLookupsWriter(GraphLookupsSource.Of(patch, over, EntriesOf(after), path => now.GetValueOrDefault(path)?.Extract, moved, CSharpGenerators.Tells), over).Write(
                _files,
                _temp.Path,
                counted => new(Blob, CodeGraphLinker.Revision, null, null, counted.Nodes, 0, [], [], counted.Names, counted.NextNode, counted.NextFile),
                TestContext.Current.CancellationToken));

            static LinkPatchTree TreeOf(Dictionary<string, CodeGraphFile> files) => new([.. files.Select(file => KeyValuePair.Create(file.Key, file.Value.Language))], path => files.GetValueOrDefault(path), TreeRoots.Any);

            static Dictionary<string, int> Counts(IReadOnlyDictionary<string, int> were, Dictionary<string, int> moved)
                => were.Keys.Union(moved.Keys, StringComparer.Ordinal).ToDictionary(key => key, key => were.GetValueOrDefault(key) + moved.GetValueOrDefault(key), StringComparer.Ordinal)
                    .Where(count => count.Value != 0).ToDictionary(StringComparer.Ordinal);
        }

        /// <summary>What was written last, opened anew: no block of it read but its directory.</summary>
        public GraphLookupsKept Opened() => new([.. _written!.Layers.Select(layer => new GraphLookupsLayer(layer.Name, new GraphTables(_files, FileOf(layer))))], _written.Made);

        /// <summary>What was written last with the change to <paramref name="after"/> linked from it alone, or the whole again where only that tells, with the whole link it is held to.</summary>
        public (CodeGraphFile[] Tree, CodeGraphLinked Linked, GraphLookupsKept Kept) Changed(CodeGraphFile[] tree, CodeGraphLinked linked, GraphLookupsKept kept, CodeGraphFile[] after)
        {
            Assert.Same(_written, kept);
            Assert.Same(_linked, linked);
            var whole = CodeGraphLinker.Link(after, TreeRoots.Any);
            return (after, _linked = whole, Patched(tree, after, whole, "a change") ?? Write(after, whole));
        }

        public IEnumerable<string> Differences(CodebaseGraphRead view, GraphLookupsKept kept)
        {
            var held = new GraphLookupsHeld(view);

            return GraphLookupsAlike.Differences(held, new GraphLookupsFile(kept, view.Extract, () => held, Assert.Fail), HandlesOf(view), view.Files.Keys)
                .Concat(kept.Made.Names == held.Names && kept.Made.Nodes == view.Symbols.Nodes.Count ? [] : [$"counts: {held.Names} names of {view.Symbols.Nodes.Count} nodes and {kept.Made.Names} of {kept.Made.Nodes}"]);
        }

        public void Dispose() => _temp.Dispose();
    }
}
