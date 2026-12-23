using System.Globalization;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// The link of a change made with no link of the tree in the process (<see cref="LinkPatcher"/>): what it moves of what the link
/// before it answers and keeps is what the whole link of the tree as it stands does.
/// </summary>
public sealed class LinkPatcherTests
{
    /// <summary>
    /// Over trees made at random and one small change of one file at a time made at random, what the link of the first tree
    /// answers and keeps, changed by each patch after it, is what the whole link of the tree as it then stands does: every
    /// node, edge, count and sign, how often what is given more than once is, who holds each key - and no reader of a key
    /// is left out, for one left out is a file a later change never finds again.
    /// </summary>
    [Theory]
    [InlineData(20_231)]
    [InlineData(71_509)]
    [InlineData(403_117)]
    [InlineData(918_273)]
    public void WhatAPatchMoves_IsWhatTheWholeLinkOfTheTreeDoes_OverTreesAndChangesMadeAtRandom(int seed)
    {
        var random = new Random(seed);
        var (made, alone) = (0, 0);

        for (var round = 0; round < 40; round++)
        {
            var tree = Enumerable.Range(0, 12).Select(_ => CodeGraphLinkerTests.RandomFile(random)).DistinctBy(file => file.Path).ToArray();
            var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, TreeRoots.Any));

            for (var change = 0; change < 12; change++)
            {
                var after = CodeGraphLinkerTests.Changed(random, tree);
                var patch = Patched(kept, tree, after, string.Create(CultureInfo.InvariantCulture, $"seed {seed}, round {round}, change {change}"));

                (made, alone) = (made + (patch is null ? 0 : 1), alone + (patch is { } one && one.Reached.Found < after.Length ? 1 : 0));
                kept = patch is null ? new LinkKeptHeld(CodeGraphLinker.Link(after, TreeRoots.Any)) : kept;
                tree = after;
            }
        }

        // The row holds of patches, and of ones that did not find every file.
        Assert.True(made > 300, $"{made} of 480 changes were patched");
        Assert.True(alone > 100, $"{alone} of {made} patches found fewer files than the tree holds");
    }

    /// <summary>
    /// A line moved in a file, in trees of ten, a hundred and three hundred files whose every other file calls what the first declares, and a file of
    /// none: the files found are the one changed alone, however many call it, and those held with their extracts what it reads.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(300)]
    public void APatch_FindsTheFilesTheChangeReachesAlone_HoweverManyTheTreeHolds(int size)
    {
        static CodeGraphFile Called(string name, int line) => File("f0.t", [new ExtractNode($"t:{name}", CodeNodeKinds.Member, name, name, line, line, name) { MinArity = 0, MaxArity = 0 }]);

        CodeGraphFile[] tree = [Called("Run", 1), .. Enumerable.Range(1, size - 1).Select(at => File($"f{at}.t", [new ExtractNode($"t:Go{at}", CodeNodeKinds.Member, $"Go{at}", $"Go{at}", 1, 1, $"Go{at}") { MinArity = 0, MaxArity = 0 }]))];
        var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, TreeRoots.Any));

        CodeGraphFile[] moved = [Called("Run", 9), .. tree[1..]];
        var line = Patched(kept, tree, moved, "a line moved");

        Assert.Equal((1, 1), (line!.Reached.Found, line.Reached.Held));

        var name = Patched(kept, moved, [Called("Stop", 9), .. tree[1..]], "a name changed");

        Assert.Equal((1, 1), (name!.Reached.Found, name.Reached.Held));
    }

    /// <summary>
    /// A tree that stands elsewhere than the one its record is of, no file of it changed: each import by the machine's path is found again, alone.
    /// </summary>
    [Fact]
    public void APatchOfATreeStandingElsewhere_FindsWhatReadWhereItStandsAlone()
    {
        CodeGraphFile[] tree =
        [
            new CodeGraphFile("cfg/.eslintrc.json", "json", new FileExtract([]) { Imports = [new(CodeImportForms.Machine, "/one/shared/base.json", 1), new(CodeImportForms.Machine, "/two/shared/base.json", 2)] }),
            new CodeGraphFile("shared/base.json", "json", new FileExtract([])),
            new CodeGraphFile("shared/other.json", "json", new FileExtract([])),
        ];
        var two = new CodeGraphTreeRoot("/two", () => StringComparer.Ordinal);
        var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal)));

        var patch = Patched(kept, tree, tree, "moved", new CodeGraphTreeRoot("/one", () => StringComparer.Ordinal), two);

        Assert.Equal(1, patch!.Reached.Found);
        Assert.Contains(kept.Edges, edge => edge is { From: "file:cfg/.eslintrc.json", To: "file:shared/base.json", Line: 2 });
    }

    /// <summary>
    /// A change is linked from the record only while that finds no more references than a link of the whole tree does: past that the whole link is asked for, whatever the change reaches.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(9, true)]
    public void APatch_IsMadeOnlyWhileItIsLessWorkThanTheWholeLink(int callers, bool whole)
    {
        static CodeGraphFile Calls(string path, int calls, string name) => new(path, "t", new FileExtract([new ExtractNode($"t:{path}", CodeNodeKinds.Member, path, path, 1, 1, path) { MinArity = 0, MaxArity = 0 }])
        {
            References = [.. Enumerable.Range(0, calls).Select(line => new ExtractReference($"t:{path}", CodeEdgeKinds.Calls, name, line + 1))],
        });

        CodeGraphFile Named(string name) => File("f.t", [new ExtractNode($"t:{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { MinArity = 0, MaxArity = 0 }]);
        CodeGraphFile[] rest = [.. Enumerable.Range(0, 10).Select(at => Calls($"g{at}.t", 10, at < callers ? "Run" : "Other"))];
        var (was, now) = (rest.Append(Named("Run")).ToDictionary(file => file.Path), rest.Append(Named("Stop")).ToDictionary(file => file.Path));
        var kept = new LinkKeptHeld(CodeGraphLinker.Link([.. was.Values], TreeRoots.Any));

        var patch = LinkPatcher.Make(kept, Of(was), Of(now), ["f.t"], keyNaming: null, TestContext.Current.CancellationToken, whole: 100);

        Assert.Equal(whole, patch is null);

        static LinkPatchTree Of(Dictionary<string, CodeGraphFile> files) => new([.. files.Select(file => KeyValuePair.Create(file.Key, file.Value.Language))], files.GetValueOrDefault, TreeRoots.Any);
    }

    /// <summary>
    /// A file asked for some keys is gone through for those alone: what its nodes hold of them is what a reading of every key says, and of
    /// no other key is anything of a node made.
    /// </summary>
    [Fact]
    public void AFileAskedForSomeKeys_IsToldOfThoseAlone_AsAReadingOfEveryKeyTellsThem()
    {
        var file = File("f.t", [.. new[] { "Run", "Stop", "Go" }.Select(name => new ExtractNode($"t:{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { MinArity = 0, MaxArity = 0 })]);
        HashSet<uint> asked = [LinkKeyHash.Of(CodeGraphLinker.Read.Name, "Stop"), LinkKeyHash.Of(CodeGraphLinker.Read.Id, "t:Go")];
        var whole = new CodeGraphLinker.PartsReader(TreeRoots.Any).Of(file);
        var some = new CodeGraphLinker.PartsReader(TreeRoots.Any).Of(file, asked);

        Assert.Equal(asked.Order(), some.Nodes.Keys.Order());
        Assert.All(asked, key => Assert.Equal(whole.Parts[key], some.Parts[key]));
        Assert.All(asked, key => Assert.Equal(whole.Nodes[key], some.Nodes[key]));
        Assert.Equal([1], some.Nodes[LinkKeyHash.Of(CodeGraphLinker.Read.Name, "Stop")]);
        Assert.Superset(asked, whole.Nodes.Keys.ToHashSet());
        Assert.True(whole.Nodes.Count > 6, $"{whole.Nodes.Count} keys");
    }

    /// <summary>
    /// Types built on one another come round in what the dispatches ask, and a change of a type built on one of them is patched all the same: what a
    /// cycle read is named alike whichever of its types was asked first, so the patch finds the changed file alone.
    /// </summary>
    [Fact]
    public void AChangeOfATypeBuiltOnTypesBuiltOnOneAnother_IsPatched()
    {
        static CodeGraphFile Built(string name, string on, params string[] members) => new($"{name}.t", "t", new FileExtract([
            new ExtractNode($"t:{name}", CodeNodeKinds.Type, name, name, 1, 1, name),
            .. members.Select(member => new ExtractNode($"t:{name}.{member}", CodeNodeKinds.Member, member, $"{name}.{member}", 1, 1, member) { Scope = name, Parent = $"t:{name}", MinArity = 0, MaxArity = 0 })])
        {
            References = [new ExtractReference($"t:{name}", CodeEdgeKinds.Implements, on, 1)],
        });

        CodeGraphFile[] tree = [Built("A", "B", "Run"), Built("B", "C", "Stop"), Built("C", "A", "Go"), Built("D", "A", "Run"), Built("E", "C", "Go")];
        var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, TreeRoots.Any));
        CodeGraphFile[] derived = [.. tree[..3], Built("D", "A", "Run", "Stop"), tree[4]];

        Assert.Equal(1, Patched(kept, tree, derived, "a type built on the cycle")?.Reached.Found);

        // One of the cycle's own changed: every type of it, and each built on one, asks it.
        CodeGraphFile[] within = [Built("A", "B", "Run", "Stop"), .. derived[1..]];
        Assert.NotNull(Patched(kept, derived, within, "a type of the cycle"));
        Assert.NotNull(Patched(kept, within, [Built("A", "B", "Run"), Built("B", "E", "Stop"), .. within[2..]], "the cycle moved"));
    }

    /// <summary>
    /// A macro of a framework no longer a test's is told to a test written by a macro that calls it, though what declares the macro between stands in
    /// neither link when it is first asked: the test is found, and its edge goes.
    /// </summary>
    [Fact]
    public void AMacroNoLongerATests_IsToldThroughTheMacroBetween()
    {
        static ExtractNode Member(string name) => new($"t:{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { MinArity = 0, MaxArity = 0 };
        static CodeGraphFile Calling(string path, ExtractNode node, string called) => new(path, "t", new FileExtract([node]) { References = [new ExtractReference(node.Id, CodeEdgeKinds.Calls, called, 1)] });
        static CodeGraphFile Framework(bool test) => File("t.h", [Member("TEST") with { SubKind = "macro", Test = test }]);

        CodeGraphFile[] tree = [Framework(true), Calling("my.h", Member("MY_TEST") with { SubKind = "macro" }, "TEST"), Calling("c.t", Member("Case") with { TestByMacro = true }, "MY_TEST")];
        var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, TreeRoots.Any));
        Assert.Contains(kept.Edges, edge => edge is { From: "t:Case", Kind: CodeEdgeKinds.Tests });

        Assert.NotNull(Patched(kept, tree, [Framework(false), .. tree[1..]], "no test's any more"));
        Assert.DoesNotContain(kept.Edges, edge => edge.Kind == CodeEdgeKinds.Tests);

        Assert.NotNull(Patched(kept, [Framework(false), .. tree[1..]], tree, "a test's again"));
        Assert.Contains(kept.Edges, edge => edge is { From: "t:Case", Kind: CodeEdgeKinds.Tests });
    }

    /// <summary>
    /// A file read in the scope a directory above it names is held by the names it has there: a call come through an alias of its type finds it by that name.
    /// </summary>
    [Fact]
    public void AFileReadInItsDirectorysScope_IsHeldByTheNamesItHasThere()
    {
        var names = new CodeGraphFile("web/_names.t", "t", new FileExtract([]) { Imports = [new ExtractImport(CodeImportForms.Directory, "Shop.Web", 1) { Namespace = true }] });
        var cart = new CodeGraphFile("web/cart.t", "t", new FileExtract([
            new ExtractNode("t:web.Cart", CodeNodeKinds.Type, "Cart", "web.Cart", 1, 1, "web.Cart") { Scope = QualifiedName.Of("web") },
            new ExtractNode("t:web.Cart.Show", CodeNodeKinds.Member, "Show", "web.Cart.Show", 1, 1, "Show") { Scope = QualifiedName.Of("web.Cart"), Parent = "t:web.Cart", MinArity = 0, MaxArity = 0 },
            new ExtractNode("t:web.Other", CodeNodeKinds.Type, "Other", "web.Other", 1, 1, "web.Other") { Scope = QualifiedName.Of("web") }])
        {
            FolderScope = "web",
        });

        static CodeGraphFile Page(bool calls) => new("page.t", "t", new FileExtract([new ExtractNode("t:Go", CodeNodeKinds.Member, "Go", "Go", 1, 1, "Go") { MinArity = 0, MaxArity = 0 }])
        {
            Imports = calls ? [new ExtractImport(CodeImportForms.Scope, "Shop.Web.Cart", 1) { Prefix = "C" }] : [],
            References = calls ? [new ExtractReference("t:Go", CodeEdgeKinds.Calls, "Show", 2) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, "C") }] : [],
        });

        CodeGraphFile[] tree = [names, cart, Page(false)];
        var kept = new LinkKeptHeld(CodeGraphLinker.Link(tree, TreeRoots.Any));

        Assert.NotNull(Patched(kept, tree, [names, cart, Page(true)], "a call through an alias"));
        Assert.Contains(kept.Edges, edge => edge is { From: "t:Go", To: "t:web.Cart.Show", Kind: CodeEdgeKinds.Calls });
    }

    /// <summary>
    /// The numbers entries lying one over another hold are the same read one at a time as read together, whatever each took out and put in; and
    /// the first of them is come to in as many steps however many there are.
    /// </summary>
    [Fact]
    public void NumbersReadOneAtATime_AreThoseReadTogether_AndTheFirstCostsTheSameHoweverManyThereAre()
    {
        var random = new Random(52_817);

        for (var round = 0; round < 200; round++)
        {
            byte[][] entries = [.. Enumerable.Range(0, random.Next(1, 5)).Select(_ => GraphNumbers.Written(Some(), Some()))];
            ReadOnlyMemory<byte>[] alike = [.. entries];
            var each = GraphNumbers.Each(alike).ToList();

            Assert.Equal(GraphNumbers.Of(alike), each.Order());
        }

        long[] steps = [.. new[] { 10, 1_000 }.Select(size =>
        {
            ReadOnlyMemory<byte>[] alike = [GraphNumbers.Written([], Enumerable.Range(0, size)), GraphNumbers.Written([0, 1], [])];
            return Core.Work.Counted(() => Assert.Equal(2, GraphNumbers.Each(alike).First()));
        })];

        Assert.Equal([5, 5], steps);

        IEnumerable<int> Some() => Enumerable.Range(0, 12).Where(_ => random.Next(3) == 0).ToList();
    }

    /// <summary>
    /// What a change of each of more files costs is as much more as the files are more: each renames what files of its own call, so each is found with those, once.
    /// </summary>
    [Fact]
    public void APatchOfMoreFiles_TakesWorkLinearInTheFilesChanged()
    {
        LinearWork.Holds(
            files =>
            {
                CodeGraphFile[] calling = [.. Enumerable.Range(0, files).SelectMany(at => Enumerable.Range(0, 3).Select(by => Holding($"c{at}.{by}.t", $"C{at}x{by}", 5, new ExtractReference($"t:C{at}x{by}", CodeEdgeKinds.Calls, $"Run{at}", 9))))];
                CodeGraphFile[] was = [.. Enumerable.Range(0, files).Select(at => Holding($"f{at}.t", $"Run{at}", 5)), .. calling];
                CodeGraphFile[] now = [.. Enumerable.Range(0, files).Select(at => Holding($"f{at}.t", $"Go{at}", 5)), .. calling];

                return Patching(was, now, patch => Assert.Equal((4 * files, 3), (patch.Reached.Found, patch.Reached.Links)));
            },
            20,
            "a patch of files changed",
            operations: true);
    }

    /// <summary>
    /// A change that is carried from type to type, a link of the part further each time - each type's base is found through the
    /// base of the one before it - goes through what each file holds once, however many links it takes: what each more reference of each file costs is linear in
    /// the files, though each is one link more, and so is the memory made for it.
    /// </summary>
    [Fact]
    public void APatchCarriedFurther_GoesThroughWhatEachFileHoldsOnce_HoweverManyLinksItTakes()
    {
        const int More = 200;

        LinearWork.Grows(levels => Core.Work.Counted(Carried(levels, More), operations: true) - Core.Work.Counted(Carried(levels, 0), operations: true), 8, "what the files a change is carried to hold");

        long[] made = [.. new[] { 8, 24 }.Select(levels => Made(levels, More) - Made(levels, 0))];
        Assert.True(made[1] < 5 * made[0], $"three times the files took {made[1]} bytes for {made[0]}");

        static long Made(int levels, int more)
        {
            var patching = Carried(levels, more);
            var before = GC.GetAllocatedBytesForCurrentThread();
            patching();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        // T1 is built on another type, and each after it on the type nested in the base of the one before.
        static Action Carried(int levels, int more)
        {
            static string Nested(string root, int depth) => root + string.Concat(Enumerable.Repeat(".N", depth));

            var nested = File("a.t", [.. Enumerable.Range(0, levels + 1).SelectMany(depth => new[] { Type(Nested("S", depth)), Type(Nested("U", depth)) })]);
            CodeGraphFile[] after = [.. Enumerable.Range(2, levels - 1).Select(level => Built(level, new ExtractReference($"t:T{level}", CodeEdgeKinds.Inherits, "N", 1) { Qualifier = new ExtractQualifier(CodeQualifierKinds.Named, $"T{level - 1}") }, more))];

            CodeGraphFile First(string root) => Built(1, new ExtractReference("t:T1", CodeEdgeKinds.Inherits, root, 1), more);

            return Patching([nested, First("S"), .. after], [nested, First("U"), .. after], patch =>
            {
                Assert.Equal(levels, patch.Reached.Found);
                Assert.True(patch.Reached.Links >= levels, $"{levels} files took {patch.Reached.Links} links");
            });
        }

        static CodeGraphFile Built(int level, ExtractReference inherits, int more)
        {
            var held = Holding($"t{level}.t", $"M{level}", more);
            return held with { Extract = held.Extract! with { Nodes = [Type($"T{level}"), .. held.Extract.Nodes], References = [inherits, .. held.Extract.References] } };
        }

        static ExtractNode Type(string qualified) => new($"t:{qualified}", CodeNodeKinds.Type, qualified[(qualified.LastIndexOf('.') + 1)..], qualified, 1, 1, qualified)
        {
            Scope = qualified.Contains('.', StringComparison.Ordinal) ? (QualifiedName?)qualified[..qualified.LastIndexOf('.')] : null,
        };
    }

    /// <summary>The file at <paramref name="path"/> that declares the member <paramref name="name"/>, which calls itself <paramref name="calls"/> times and makes <paramref name="more"/>.</summary>
    private static CodeGraphFile Holding(string path, string name, int calls, params ExtractReference[] more)
        => new(path, "t", new FileExtract([new ExtractNode($"t:{name}", CodeNodeKinds.Member, name, name, 1, 1, name) { MinArity = 0, MaxArity = 0 }])
        {
            References = [.. Enumerable.Range(0, calls).Select(at => new ExtractReference($"t:{name}", CodeEdgeKinds.Calls, name, at + 2)), .. more],
        });

    /// <summary>The making of the patch of the link of <paramref name="was"/> for <paramref name="now"/>, held to what the whole link of it is first, whose patch <paramref name="held"/> is asked of.</summary>
    private static Action Patching(CodeGraphFile[] was, CodeGraphFile[] now, Action<LinkPatch> held)
    {
        held(Patched(new LinkKeptHeld(CodeGraphLinker.Link(was, TreeRoots.Any)), was, now, "carried")!);

        var kept = new LinkKeptHeld(CodeGraphLinker.Link(was, TreeRoots.Any));
        var changed = was.Where(file => !now.Contains(file)).Select(file => file.Path).ToList();
        var (before, after) = (TreeOf(was.ToDictionary(file => file.Path, StringComparer.Ordinal), null), TreeOf(now.ToDictionary(file => file.Path, StringComparer.Ordinal), null));

        return () => LinkPatcher.Make(kept, before, after, changed, keyNaming: null, CancellationToken.None);
    }

    private static LinkPatchTree TreeOf(Dictionary<string, CodeGraphFile> files, CodeGraphTreeRoot? root) => new([.. files.Select(file => KeyValuePair.Create(file.Key, file.Value.Language))], path => files.GetValueOrDefault(path), root ?? TreeRoots.Any);

    private static CodeGraphFile File(string path, IReadOnlyList<ExtractNode> nodes) => new(path, "t", new FileExtract(nodes));

    /// <summary>
    /// The patch of <paramref name="kept"/>, of <paramref name="before"/>, for <paramref name="after"/>, made of it and held to leave
    /// what the whole link of <paramref name="after"/> does; none where only a whole link tells.
    /// </summary>
    internal static LinkPatch? Patched(LinkKeptHeld kept, IReadOnlyList<CodeGraphFile> before, IReadOnlyList<CodeGraphFile> after, string where, CodeGraphTreeRoot? stood = null, CodeGraphTreeRoot? stands = null)
    {
        var (was, now) = (before.ToDictionary(file => file.Path, StringComparer.Ordinal), after.ToDictionary(file => file.Path, StringComparer.Ordinal));
        var changed = was.Keys.Union(now.Keys, StringComparer.Ordinal).Where(path => !ReferenceEquals(was.GetValueOrDefault(path), now.GetValueOrDefault(path)));
        var patch = LinkPatcher.Make(kept, TreeOf(was, stood), TreeOf(now, stands), changed, keyNaming: null, TestContext.Current.CancellationToken);

        if (patch is null)
        {
            return null;
        }

        kept.Take(patch);
        var linked = CodeGraphLinker.Link(after, stands ?? TreeRoots.Any);
        var whole = new LinkKeptHeld(linked);

        Alike("edges", whole.Edges.Select(edge => edge.ToString()), kept.Edges.Select(edge => edge.ToString()));
        Alike("nodes", whole.Nodes.Values.Select(Written), kept.Nodes.Values.Select(Written));
        Alike("external", whole.External.Select(Counted), kept.External.Select(Counted));
        Alike("signs", whole.Signs.Select(node => $"{node.Key}: {string.Join(' ', node.Value)}"), kept.Signs.Select(node => $"{node.Key}: {string.Join(' ', node.Value)}"));
        Alike("kinds", whole.Kinds.Select(Counted), kept.Kinds.Select(Counted));
        Alike("schemes", whole.Schemes.Select(Counted), kept.Schemes.Select(Counted));
        Alike("given", whole.Given.Select(given => $"{given.Key}: {string.Join(' ', given.Value)}"), kept.Given.Select(given => $"{given.Key}: {string.Join(' ', given.Value)}"));
        Alike("holds", whole.Holds, kept.Holds);

        // More readers of a key than there are pick more files than need be; one fewer is a file never found again. A part of reads is no key: what is read
        // through one is told by the keys, whatever parts the reads of a cycle are cut in.
        var (hashes, readers, of) = (new LinkKeyHashes(linked.Memory!.Keys, linked.Join!), kept.Readers, whole.Readers);
        Alike("readers left out", [], linked.Memory!.Keys.Every()
            .SelectMany(key => (of.GetValueOrDefault(hashes[key.Number]) ?? []).Where(path => readers.GetValueOrDefault(hashes[key.Number])?.Contains(path) != true).Select(path => $"{(CodeGraphLinker.Read)key.Table} '{key.Text?.Invoke()}': {path}")));
        return patch;

        void Alike(string what, IEnumerable<string> one, IEnumerable<string> other)
        {
            var (expected, held) = (one.ToHashSet(StringComparer.Ordinal), other.ToHashSet(StringComparer.Ordinal));
            Assert.True(expected.SetEquals(held), $"{where}: {what}: missing [{string.Join("; ", expected.Except(held))}], left over [{string.Join("; ", held.Except(expected))}]");
        }

        static string Written(CodeGraphSymbol node) => $"{node.Id} {node.Kind} {string.Join(',', node.Paths)} {string.Join(',', node.Names?.Copied ?? [])} {string.Join(',', node.Names?.Embedded ?? [])} {node.Set?.Id}";

        static string Counted(KeyValuePair<string, int> count) => string.Create(CultureInfo.InvariantCulture, $"{count.Key}: {count.Value}");
    }
}
