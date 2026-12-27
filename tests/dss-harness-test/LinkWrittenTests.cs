using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The whole link that is written and never linked from (<see cref="CodeGraphLinker.Written"/>): its lookups are byte for byte those of the link kept in
/// memory, whose passes it is made by, and its edges are the records put in order that those of a sorted set are.
/// </summary>
public sealed class LinkWrittenTests
{
    private const string Blob = "0000000000000000000000000000000000000000";

    /// <summary>Over trees made at random, the lookups of the link that is written are those of the link kept, byte for byte, and both count alike.</summary>
    [Theory]
    [InlineData(20_231)]
    [InlineData(403_117)]
    [InlineData(772_009)]
    public void ALinkThatIsWritten_GivesTheLookupsTheLinkKeptDoes_OverTreesMadeAtRandom(int seed)
    {
        var random = new Random(seed);

        for (var round = 0; round < 60; round++)
        {
            Alike([.. Enumerable.Range(0, 14).Select(_ => CodeGraphLinkerTests.RandomFile(random)).DistinctBy(file => file.Path)], string.Create(CultureInfo.InvariantCulture, $"seed {seed}, round {round}"));
        }
    }

    /// <summary>So are they over the tree of each language's fixture: its tests, its documents and what reads them, its projects.</summary>
    [Fact]
    public void ALinkThatIsWritten_GivesTheLookupsTheLinkKeptDoes_OverEachFixturesTree()
    {
        foreach (var fixture in AffectedFixture.All)
        {
            Alike([.. fixture.Files.DistinctBy(file => file.Path).Select(file => Read(file.Path, file.Text))], fixture.GetType().Name);
        }
    }

    /// <summary>So are they over the trees of the repository's served fixtures together, whose code names each other's declarations by what they share.</summary>
    [Fact]
    public void ALinkThatIsWritten_GivesTheLookupsTheLinkKeptDoes_OverTheServedFixtures()
    {
        var root = Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "codebase-graph", "serving");
        CodeGraphFile[] tree = [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(file => Read(Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllText(file)))];

        Alike(tree, "the served fixtures");
        Assert.NotEmpty(CodeGraphLinker.Link(tree, TreeRoots.Any).Edges);
    }

    /// <summary>Edges given at random, many of them of one place, are held once each in the one order of edges, as sure as the surest, with how often each was given, asked by either end.</summary>
    [Fact]
    public void EdgesGiven_AreHeldOnceInTheirOrder_AsSureAsTheSurest()
    {
        var random = new Random(55_021);
        var given = new List<CodeEdge>();
        var edges = new EdgesGiven();

        // Lines at both ends of what a number holds: an edge's line is any its extract says.
        int[] lines = [0, 1, 7, 300, 70_000, int.MaxValue, -1, int.MinValue];

        for (var at = 0; at < 200_000; at++)
        {
            var edge = new CodeEdge($"t:{random.Next(300)}", $"t:Ä{random.Next(20)}", CodeEdgeKinds.All[random.Next(3)], lines[random.Next(lines.Length)], CodeConfidences.All[random.Next(4)]);
            given.Add(edge);
            edges.Give(edge);
        }

        var calls = edges.Ordered(edge => edge.Kind == CodeEdgeKinds.All[1]);
        var whole = edges.Whole();
        CodeEdge[] expected = [.. given.GroupBy(edge => edge with { Confidence = CodeConfidences.Exact }).Select(alike => alike.MinBy(edge => CodeConfidences.Rank(edge.Confidence))!).Order(KeptOutput.EdgeOrder)];
        string[] nodes = [.. expected.Select(edge => edge.From).Distinct().Order(StringComparer.Ordinal)];

        Assert.Equal(expected.Length, whole.Count);
        Assert.Equal(nodes, whole.Nodes);
        Assert.Equal(expected, nodes.SelectMany(whole.From));
        Assert.Equal(expected.Where(edge => edge.To == "t:Ä3"), whole.To("t:Ä3"));
        Assert.Equal(expected.Where(edge => edge.Kind == CodeEdgeKinds.All[1]), nodes.SelectMany(calls.From));
        Assert.Empty(whole.From("t:none"));
        Assert.Equal(given.Count, whole.GivenOften.Sum(edge => edge.Times.Sum()) + whole.Count - whole.GivenOften.Count());
    }

    /// <summary>What putting edges in order costs is a step each edge a part of its record, however many they are and however many leave one node.</summary>
    [Fact]
    public void PuttingEdgesInOrder_CostsAsManyStepsAnEdge_HoweverManyLeaveOneNode()
    {
        // The same nodes and the same span of lines, so a record is of as many parts.
        Assert.Equal(8.0, (double)Steps(80_000) / Steps(10_000), 1);

        static long Steps(int count)
        {
            var edges = new EdgesGiven();

            for (var at = 0; at < count; at++)
            {
                edges.Give(new CodeEdge("t:One", $"t:{at % 1_000}", CodeEdgeKinds.Calls, (at * 7_919) % 100_000, CodeConfidences.Exact));
            }

            return Work.Counted(() => _ = edges.Whole());
        }
    }

    /// <summary>
    /// The extracts a whole link reads back from the disk are read side by side, each once: two are under way at one time wherever a sync works on more than one processor.
    /// Red where one is read only once the one before it was: no second read ever joins the first, whose wait then ends unmet.
    /// </summary>
    [Fact]
    public void ExtractsKeptOnTheDisk_AreReadBackSideBySide_EachOnce()
    {
        var token = TestContext.Current.CancellationToken;
        using var both = new CountdownEvent(2);
        var (reads, met) = (0, 0);
        var kept = new CodeGraphKeptExtracts((path, _) =>
        {
            if (Interlocked.Increment(ref reads) <= 2)
            {
                both.Signal();

                if (both.Wait(TestBound.Hang.Span, token))
                {
                    Interlocked.Increment(ref met);
                }
            }

            return new FileExtract([new ExtractNode($"t:{path}", CodeNodeKinds.Type, path, path, 1, 1, string.Empty)]);
        });

        _ = CodeGraphLinker.Written([.. Enumerable.Range(0, 40).Select(at => $"f{at:D2}.t").Select(path => CodeGraphFile.Kept(path, "t", kept.Of(path, path)))], TreeRoots.Any, keyNaming: null);

        Assert.Equal((40, CodebaseGraphService.ReadTogether > 1 ? 2 : 1), (reads, met));
    }

    /// <summary>The lookups' tables made side by side are, byte for byte, those made one after another, as a count of the work has them: no table is made of what another makes.</summary>
    [Fact]
    public void TheTablesMadeSideBySide_AreThoseMadeOneAfterAnother()
    {
        var random = new Random(918_273);
        CodeGraphFile[] tree = [.. Enumerable.Range(0, 400).Select(at => CodeGraphLinkerTests.RandomFile(random, $"d{at % 7}/f{at:D3}.t"))];
        byte[] alone = [];

        _ = Work.Counted(() => alone = Lookups(tree));

        for (var again = 0; again < 5; again++)
        {
            Assert.True(alone.AsSpan().SequenceEqual(Lookups(tree)), $"side by side, time {again}, the lookups are not the same");
        }
    }

    private static CodeGraphFile Read(string path, string text)
        => CodeGraphExtractors.OfThisBuild.Route(path, text).Extractor is { } extractor
            ? new CodeGraphFile(path, extractor.Language, extractor.Extract(new CodeFileInput(path, text)).WithDigests(text))
            : new CodeGraphFile(path, null, null);

    private static void Alike(IReadOnlyList<CodeGraphFile> tree, string where)
    {
        var (kept, written) = (CodeGraphLinker.Link(tree, TreeRoots.Any), CodeGraphLinker.Written(tree, TreeRoots.Any, keyNaming: null));

        Assert.Equal(kept.Edges.Count, written.Output.Edges.Count);
        Assert.Equal(kept.Kinds!, written.Output.Kinds);
        Assert.Equal(kept.Schemes!, written.Schemes);
        Assert.Equal(kept.References, written.References);
        Assert.True(
            Lookups(tree, (entries, byPath) => GraphLookupsSource.Of(kept, entries, byPath, CSharpGenerators.Tells)).AsSpan()
                .SequenceEqual(Lookups(tree, (entries, byPath) => GraphLookupsSource.Of(written, entries, byPath, CSharpGenerators.Tells))),
            $"{where}: the lookups are not the same");
    }

    private static byte[] Lookups(IReadOnlyList<CodeGraphFile> tree)
        => Lookups(tree, (entries, byPath) => GraphLookupsSource.Of(CodeGraphLinker.Written(tree, TreeRoots.Any, keyNaming: null), entries, byPath, CSharpGenerators.Tells));

    /// <summary>The file of the lookups <paramref name="source"/> gives of <paramref name="tree"/>.</summary>
    private static byte[] Lookups(IReadOnlyList<CodeGraphFile> tree, Func<Dictionary<string, CodeGraphFileEntry>, Dictionary<string, CodeGraphFile>, GraphLookupsSource> source)
    {
        using var temp = new TempDirectory();
        var entries = tree.ToDictionary(
            file => file.Path,
            file => new CodeGraphFileEntry(Blob, CodeFileStates.Parsed, 1) { Language = file.Language, Lines = 1, Extract = file.Extract is null ? null : CodeGraphIds.ExtractName(Blob, file.Path, file.Language ?? "t", 1) },
            StringComparer.Ordinal);
        var lookups = Assert.IsType<GraphLookupsKept>(new GraphLookupsWriter(source(entries, tree.ToDictionary(file => file.Path, StringComparer.Ordinal)), beneath: null).Write(
            new HarnessFactory().FileSystem,
            temp.Path,
            counted => new(Blob, CodeGraphLinker.Revision, null, null, counted.Nodes, 0, [], [], counted.Names, counted.NextNode, counted.NextFile),
            TestContext.Current.CancellationToken));
        return File.ReadAllBytes(temp.Combine(Assert.Single(lookups.Layers).Name!));
    }
}
