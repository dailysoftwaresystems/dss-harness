using DssHarness.Core.Codebase;
using DssHarness.Core.Commands;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>Change-first's ground (value 371): the line diff, the declarations a change touched, and what a tree holds otherwise than its base.</summary>
public sealed class CodebaseGraphChangesTests
{
    private const string Component = "<template>\n  <p>one</p>\n</template>\n<script setup>\ntrack(1);\nfunction add() {}\ntrack(2);\n</script>\n";

    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    [Fact]
    public void TheLineDiff_TellsEachRunOfNewLines_AndEachPlaceLinesWereTakenOut()
    {
        Assert.Empty(CodeLineDiff.Hunks(["a", "b"], ["a", "b"]));
        Assert.Equal([new CodeLineHunk(2, 1, 0, 2)], CodeLineDiff.Hunks(["a", "c"], ["a", "b", "c"]));
        Assert.Equal([new CodeLineHunk(2, 0, 1, 2)], CodeLineDiff.Hunks(["a", "b", "c"], ["a", "c"]));
        Assert.Equal([new CodeLineHunk(2, 1, 1, 2)], CodeLineDiff.Hunks(["a", "b", "c"], ["a", "x", "c"]));
        Assert.Equal([new CodeLineHunk(1, 2, 0, 1)], CodeLineDiff.Hunks([], ["a", "b"]));
        Assert.Equal([new CodeLineHunk(1, 0, 2, 1)], CodeLineDiff.Hunks(["a", "b"], []));
        Assert.Equal(
            [new CodeLineHunk(2, 1, 1, 2), new CodeLineHunk(4, 0, 1, 4), new CodeLineHunk(6, 2, 0, 7)],
            CodeLineDiff.Hunks(["a", "b", "c", "d", "e", "f"], ["a", "B", "c", "e", "f", "g", "h"]));
        Assert.Equal((3, 4), (new CodeLineHunk(2, 2, 3, 2).End, new CodeLineHunk(2, 2, 3, 2).TakenEnd));
    }

    /// <summary>
    /// A generated file of fifty thousand lines made again, a tenth of its lines new, is told by each line that changed and
    /// finds every one that did not, however many edits lie between the two: no line between its first and last change is
    /// taken as changed for what finding it costs. Red with the diff that took what lay between its common ends as changed
    /// whole past its most edits (MostEdits).
    /// </summary>
    [Fact]
    public void AFiftyThousandLineRegeneration_FindsItsUnchangedLines()
    {
        const int Lines = 50_000;
        List<string> before = [.. Enumerable.Range(0, Lines).Select(at => $"    public const int Value{at} = {at};")];
        List<string> after = [.. Enumerable.Range(0, Lines).Select(at => at % 10 == 0 ? $"    public const int Value{at} = {at + 1};" : before[at])];

        var hunks = CodeLineDiff.Hunks(before, after);

        Assert.Equal(Lines / 10, hunks.Count);
        Assert.Equal([.. Enumerable.Range(0, Lines / 10).Select(at => new CodeLineHunk((at * 10) + 1, 1, 1, (at * 10) + 1))], hunks);
        Assert.Equal(Lines - (Lines / 10), Lines - hunks.Sum(hunk => hunk.Count));
    }

    [Fact]
    public void ADeclaration_IsChangedByItsOwnLines_AWholeTypeByNoneOfItsMembers()
    {
        var before = Extract(("T", CodeNodeKinds.Type, 1, 9, null, "t0"), ("T.A", CodeNodeKinds.Member, 3, 5, "T", "a0"), ("T.B", CodeNodeKinds.Member, 7, 8, "T", "b0"));
        var after = Extract(("T", CodeNodeKinds.Type, 1, 9, null, "t1"), ("T.A", CodeNodeKinds.Member, 3, 5, "T", "a1"), ("T.B", CodeNodeKinds.Member, 7, 8, "T", "b0"));
        string[] old = ["class T", "{", "  A", "  {", "  }", "", "  B", "  }", "}"];
        string[] now = ["class T", "{", "  A", "  { x", "  }", "", "  B", "  }", "}"];

        var changed = Assert.Single(CodebaseGraphChanges.Compared("t.cs", before, old, after, now));

        Assert.Equal(("T.A", CodeChanges.Changed, 3, 5), (changed.Id, changed.Change, changed.Start, changed.End));
        Assert.Equal([new CodeLineHunk(4, 1, 1, 4)], changed.Lines);
    }

    [Fact]
    public void LinesTakenOutAtADeclarationsFirstLine_AreItsChange_ByItsLinesAtTheBase()
    {
        var before = Extract(("T", CodeNodeKinds.Type, 1, 7, null, "t0"), ("T.M", CodeNodeKinds.Member, 3, 6, "T", "m0"));
        var after = Extract(("T", CodeNodeKinds.Type, 1, 6, null, "t1"), ("T.M", CodeNodeKinds.Member, 3, 5, "T", "m1"));

        var changed = Assert.Single(CodebaseGraphChanges.Compared("t.cs", before, ["class T", "{", "  [Fact]", "  void M()", "  {", "  }", "}"], after, ["class T", "{", "  void M()", "  {", "  }", "}"]));

        Assert.Equal(("T.M", CodeChanges.Changed), (changed.Id, changed.Change));
        Assert.Equal([new CodeLineHunk(3, 0, 1, 3)], changed.Lines);
    }

    [Fact]
    public void AnInnerDeclarationsLines_AreNotItsContainers_WhereANewRunSpansBoth()
    {
        var before = Extract(("T", CodeNodeKinds.Type, 1, 4, null, "t0"), ("T.A", CodeNodeKinds.Member, 3, 3, "T", "a0"));
        var after = Extract(("T", CodeNodeKinds.Type, 1, 6, null, "t1"), ("T.A", CodeNodeKinds.Member, 3, 3, "T", "a0"), ("T.B", CodeNodeKinds.Member, 5, 5, "T", "b0"));

        var changed = CodebaseGraphChanges.Compared("t.cs", before, ["class T", "{", "  A", "}"], after, ["class T", "{", "  A", "  // b", "  B", "}"]);

        Assert.Equal([new CodeLineHunk(4, 1, 0, 4)], changed.Single(node => node.Id == "T").Lines);
        Assert.Equal([new CodeLineHunk(5, 1, 0, 0)], changed.Single(node => node.Id == "T.B").Lines);
    }

    [Fact]
    public void ATypesOwnLines_ChangeIt_AndAMemberTakenOutOrAdded_IsItsOwnChange_NotItsTypes()
    {
        var before = Extract(("T", CodeNodeKinds.Type, 1, 8, null, "t0"), ("T.A", CodeNodeKinds.Member, 3, 3, "T", "a0"), ("T.Gone", CodeNodeKinds.Member, 4, 5, "T", "g0"), ("T.Gone.Inner", CodeNodeKinds.Member, 5, 5, "T.Gone", "i0"), ("T.B", CodeNodeKinds.Member, 6, 7, "T", "b0"));
        var after = Extract(("T", CodeNodeKinds.Type, 1, 7, null, "t1"), ("T.A", CodeNodeKinds.Member, 3, 3, "T", "a0"), ("T.B", CodeNodeKinds.Member, 4, 5, "T", "b0"), ("T.New", CodeNodeKinds.Member, 6, 6, "T", "n0"));
        string[] old = ["class T : Base", "{", "  A", "  Gone", "  inner", "  B", "  b", "}"];
        string[] now = ["class T : Other", "{", "  A", "  B", "  b", "  New", "}"];

        var changed = CodebaseGraphChanges.Compared("t.cs", before, old, after, now);

        Assert.Equal(
            [("T", CodeChanges.Changed, null), ("T.Gone", CodeChanges.Removed, "T"), ("T.Gone.Inner", CodeChanges.Removed, "T.Gone"), ("T.New", CodeChanges.Added, "T")],
            changed.Select(node => (node.Id, node.Change, node.Parent)).OrderBy(node => node.Id, StringComparer.Ordinal));
        // The member taken out is its own change, not its type's: the type changed by its first line alone.
        Assert.Equal([new CodeLineHunk(1, 1, 1, 1)], changed.Single(node => node.Id == "T").Lines);
        Assert.Equal((4, 5), (changed.Single(node => node.Id == "T.Gone").Start, changed.Single(node => node.Id == "T.Gone").End));
        Assert.Equal([new CodeLineHunk(6, 1, 0, 0)], changed.Single(node => node.Id == "T.New").Lines);
    }

    [Fact]
    public void ADeclarationWhoseLinesMovedAlone_IsNoChange_NorIsAFileOrANamespace()
    {
        var before = Extract(("N", CodeNodeKinds.Namespace, 1, 3, null, "n0"), ("N.T", CodeNodeKinds.Type, 2, 3, "N", "t0"));
        var after = Extract(("N", CodeNodeKinds.Namespace, 1, 4, null, "n1"), ("N.T", CodeNodeKinds.Type, 3, 4, "N", "t0"));

        Assert.Empty(CodebaseGraphChanges.Compared("n.cs", before, ["namespace N", "class T", "{}"], after, ["namespace N", "using X;", "class T", "{}"]));
    }

    /// <summary>
    /// What stands for a file's top changes by the lines of no declaration beside it, whatever holds them both - nothing,
    /// a namespace, the type a program's statements are in or a component's script is - and by no other's; and what holds
    /// it, or what is beside it, changes by none of its lines.
    /// </summary>
    [Theory]
    [InlineData("src/Program.cs", "Run(1);\nRun(2);\nclass A { }\nclass B { }\n", "Run(2)", "Run(3)", "csharp:src/Program.cs:Program.<Main>$(string[])")]
    [InlineData("src/Program.cs", "Run(1);\nRun(2);\nclass A { }\nclass B { }\n", "class B", "sealed class B", "csharp:B")]
    [InlineData("app.js", "start(1);\nfunction start() {}\nstart(2);\n", "start(2)", "start(3)", "javascript:app.js.(module)")]
    [InlineData("app.py", "start(1)\ndef start(): pass\nstart(2)\n", "start(2)", "start(3)", "python:app.py.(module)")]
    [InlineData("app.py", "start(1)\ndef start(): pass\nstart(2)\n", "pass", "return", "python:app.start")]
    [InlineData("Cart.vue", Component, "track(2)", "track(3)", "vue:Cart.vue.(module)")]
    [InlineData("Cart.vue", Component, "add() {", "add(it) {", "vue:Cart.vue.add")]
    [InlineData("Cart.vue", Component, "one", "two", "vue:Cart.vue")]
    public void WhatAFilesTopDoes_IsChangedByItsOwnLinesAlone(string path, string text, string written, string instead, string changed)
    {
        var after = text.Replace(written, instead, StringComparison.Ordinal);

        Assert.Equal([changed], CodebaseGraphChanges.Compared(path, Read(text), CodeFileText.Lines(text), Read(after), CodeFileText.Lines(after)).Select(node => node.Id));

        FileExtract Read(string read)
        {
            CodeText held = read;
            return CodeGraphExtractors.OfThisBuild.Route(path, held).Extractor!.Extract(new CodeFileInput(path, held)).WithDigests(held);
        }
    }

    /// <summary>Two that stand for a page's top, its scripts on one line, are each changed by that line.</summary>
    [Fact]
    public void TwoTopsOnOneLine_AreEachChangedByIt()
    {
        static FileExtract Tops(string digest)
        {
            var extract = Extract(("a", CodeNodeKinds.Member, 1, 1, null, digest), ("b", CodeNodeKinds.Member, 1, 1, null, digest));
            return extract with { Nodes = [.. extract.Nodes.Select(node => node with { Top = true })] };
        }

        Assert.Equal(["a", "b"], CodebaseGraphChanges.Compared("page.html", Tops("0"), ["x"], Tops("1"), ["y"]).Select(node => node.Id));
    }

    /// <summary>
    /// A declaration that moved past others that changed is compared with the changes of its lines now and of those it had,
    /// and with none between them.
    /// </summary>
    [Fact]
    public void ADeclarationThatMoved_IsComparedWhereItIs_AndWhereItWas()
    {
        var before = Extract(("A", CodeNodeKinds.Member, 1, 2, null, "a0"), ("B", CodeNodeKinds.Member, 3, 4, null, "b0"), ("C", CodeNodeKinds.Member, 5, 6, null, "c0"));
        var after = Extract(("B", CodeNodeKinds.Member, 1, 2, null, "b1"), ("C", CodeNodeKinds.Member, 3, 4, null, "c0"), ("A", CodeNodeKinds.Member, 5, 6, null, "a1"));

        var changed = CodebaseGraphChanges.Compared("t.cs", before, ["a", "1", "b", "2", "c", "3"], after, ["b", "4", "c", "3", "a", "5"]);

        Assert.Equal(["B", "A"], changed.Select(node => node.Id));
        Assert.Equal([new CodeLineHunk(2, 1, 1, 4)], changed[0].Lines);
        Assert.Equal([new CodeLineHunk(1, 0, 2, 1), new CodeLineHunk(5, 2, 0, 7)], changed[1].Lines);
    }

    /// <summary>
    /// Each of thirty thousand declarations of one file that changed is compared with the changes of its own lines, and not
    /// with every other's: in work linear in them, each declaration and each of its hunks a counted step (<see cref="LinearWork.Holds"/>).
    /// </summary>
    [Fact]
    public void AFileOfThirtyThousandChangedDeclarations_IsComparedInWorkLinearInThem()
    {
        static FileExtract Read(int many, string digest) => Extract([.. Enumerable.Range(0, many).Select(at => ($"M{at}", CodeNodeKinds.Member, (at * 2) + 1, (at * 2) + 2, (string?)null, $"{digest}{at}"))]);
        static string[] Lines(int many, string body) => [.. Enumerable.Range(0, many).SelectMany(at => new[] { $"M{at}", $"{body}{at}" })];

        static void Compared(int many) => CodebaseGraphChanges.Compared("t.cs", Read(many, "0"), Lines(many, "before"), Read(many, "1"), Lines(many, "after"));

        LinearWork.Holds(many => () => Compared(many), 1_000, "a file of many changed declarations");

        const int Many = 30_000;
        var changed = CodebaseGraphChanges.Compared("t.cs", Read(Many, "0"), Lines(Many, "before"), Read(Many, "1"), Lines(Many, "after"));

        Assert.Equal(Many, changed.Count);
        Assert.All(changed, node => Assert.Equal([new CodeLineHunk(node.End, 1, 1, node.End)], node.Lines));
    }

    /// <summary>
    /// A declaration's own lines are those nothing inside it holds, however what is inside nests, meets or is ordered; a
    /// run of lines that ends before it begins has none.
    /// </summary>
    [Fact]
    public void OwnLines_AreThoseNothingInsideHolds()
    {
        var own = new CodeOwnLines([(12, 14), (3, 9), (4, 5), (10, 10)]);

        Assert.Equal([(1, 2), (11, 11), (15, 20)], own.Runs(1, 20));
        Assert.Equal([(11, 11)], own.Runs(5, 13));
        Assert.Equal([(11, 11)], own.Runs(10, 12));
        Assert.Equal([(15, 15)], own.Runs(15, 15));
        Assert.Empty(own.Runs(4, 10));
        Assert.Empty(own.Runs(20, 15));
        Assert.True(own.Meet(1, 30, 2, 8));
        Assert.False(own.Meet(1, 30, 3, 10));
        Assert.Equal([(7, 8)], new CodeOwnLines([]).Runs(7, 8));
    }

    [Fact]
    public async Task TheService_ComparesTheTreeWithItsBase_ByGitsDiffAndItsUntrackedFiles_ReadingTheBaseInMemory()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Kept.cs", "public static class Kept\n{\n    public static int One()\n    {\n        return 1;\n    }\n\n    public static int Two() => 2;\n}\n"),
            ("src/Gone.cs", "public static class Gone\n{\n    public static void Go()\n    {\n    }\n}\n"),
            ("src/Generated.g.cs", "// <auto-generated/>\npublic static class Made\n{\n    public static int One() => 1;\n}\n"),
            ("notes.txt", "a note\n"));
        var based = await tree.HeadAsync();
        tree.Write("src/Kept.cs", "public static class Kept\n{\n    public static int One()\n    {\n        return 10;\n    }\n\n    public static int Two() => 2;\n}\n");
        File.Delete(Path.Combine(tree.Tree, "src", "Gone.cs"));
        tree.Write("src/New.cs", "public static class Fresh\n{\n    public static void Begin()\n    {\n    }\n}\n");
        tree.Write("notes.txt", "a longer note\n");
        tree.Write($"{HarnessLayout.SecretSlots[0]}/key", "TOKEN=1\n");
        await tree.SyncAsync();
        var read = (await tree.CheckAsync(null, null)).Read;
        var extracts = tree.Extracts();

        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        Assert.Equal(changes.Files, await tree.Service.DifferingAsync(tree.Request(), based, _token));

        // What a declaration taken out held is taken out with it.
        Assert.Equal(based, changes.Base);
        Assert.Equal(["notes.txt", "src/Gone.cs", "src/Kept.cs", "src/New.cs"], changes.Files);
        Assert.Equal(
            [("src/Gone.cs", "Gone", CodeChanges.Removed), ("src/Gone.cs", "Gone.Go", CodeChanges.Removed), ("src/Kept.cs", "Kept.One", CodeChanges.Changed), ("src/New.cs", "Fresh", CodeChanges.Added), ("src/New.cs", "Fresh.Begin", CodeChanges.Added)],
            changes.Nodes.Select(node => (node.Path, node.Qualified, node.Change)).OrderBy(node => node.Path, StringComparer.Ordinal).ThenBy(node => node.Qualified, StringComparer.Ordinal));
        Assert.Equal([new CodeLineHunk(5, 1, 1, 5)], changes.Nodes.Single(node => node.Qualified == "Kept.One").Lines);
        Assert.Empty(changes.Uncompared);
        Assert.Equal(extracts, tree.Extracts());
    }

    /// <summary>
    /// A tree held against its base with one file changed takes as many steps whatever the files it holds: which of them each
    /// resolver binds is what the tree holds of them, never told by a look at every file. Red where it is told again.
    /// </summary>
    [Fact]
    public async Task ATreeHeldAgainstItsBase_IsToldInAsManyStepsWhateverItHolds()
    {
        var measured = new List<long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var tree = await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [], null, ExcludeGenerated: false, CodebaseGraphShape.DefaultMapTokens));
            tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

            // The run keeps an extract of each file in the tree, which init's block keeps out of what git lists: nothing git names is a file of the run's.
            tree.Exclude([.. InitService.BuildIgnoreRules(new WorktreeSettings { Root = WorktreeSettings.SeededRoot }).Select(rule => rule.Rule)]);

            for (var at = 0; at < size; at++)
            {
                tree.Write($"src/m{at + 10}.py", "def one():\n    return 1\n");
            }

            await tree.CommitAsync();
            await tree.SyncAsync();
            var based = await tree.HeadAsync();
            tree.Write("src/m10.py", "def one():\n    return 2\n");
            await tree.SyncAsync();
            var read = (await tree.CheckAsync(null, null)).Read;
            var request = tree.Request();
            CodebaseGraphChanges? changes = null;

            // What the tree holds of its files is made once, however often it is asked.
            _ = await tree.Service.ChangesAsync(request, read, based, _token);
            measured.Add(await DssHarness.Core.Work.CountedAsync(async () => changes = await tree.Service.ChangesAsync(request, read, based, _token)));

            Assert.Equal(["src/m10.py"], changes!.Files);
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// A file kept out as generated code tells no declaration, and is kept with why it could not be compared; one past the
    /// size of its own keeps no file unread.
    /// </summary>
    [Fact]
    public async Task TheService_TellsNoDeclarationOfAFileKeptOutAsGenerated_AndComparesOneWhateverItsSize()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [], null, ExcludeGenerated: true, CodebaseGraphShape.DefaultMapTokens));
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("src/Made.g.cs", "// <auto-generated/>\npublic static class Made\n{\n    public static int One() => 1;\n}\n");
        tree.Write("src/Grows.cs", "public static class Grows\n{\n    public static int One() => 1;\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var based = await tree.HeadAsync();
        tree.Write("src/Made.g.cs", "// <auto-generated/>\npublic static class Made\n{\n    public static int One() => 2;\n}\n");
        tree.Write("src/Grows.cs", "public static class Grows\n{\n" + string.Concat(Enumerable.Repeat("    // a comment that makes the file past the retired size\n", 4)) + "    public static int One() => 2;\n}\n");
        var read = (await tree.CheckAsync(null, null, "src/Made.g.cs", "src/Grows.cs")).Read;

        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        Assert.Equal(["src/Grows.cs", "src/Made.g.cs"], changes.Files);
        Assert.Contains(changes.Nodes, node => node.Qualified == "Grows.One");
        Assert.DoesNotContain(changes.Nodes, node => node.Path == "src/Made.g.cs");

        // The generated one is not said unchanged: it is kept with why it could not be compared.
        Assert.Equal([new CodeUncomparedFile("src/Made.g.cs", "kept out as generated code")], changes.Uncompared);
    }

    [Fact]
    public async Task TheService_TellsNoDeclarationOfAFileGeneratedOnOneSideAlone()
    {
        // Turns became generated code, Untold stopped being: neither side's declarations are known of the other.
        using var tree = await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [], null, ExcludeGenerated: true, CodebaseGraphShape.DefaultMapTokens));
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("src/Turns.cs", "public static class Turns\n{\n    public static int One() => 1;\n}\n");
        tree.Write("src/Untold.cs", "// <auto-generated/>\npublic static class Untold\n{\n    public static int One() => 1;\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var based = await tree.HeadAsync();
        tree.Write("src/Turns.cs", "// <auto-generated/>\npublic static class Turns\n{\n    public static int One() => 2;\n}\n");
        tree.Write("src/Untold.cs", "public static class Untold\n{\n    public static int One() => 2;\n}\n");
        var read = (await tree.CheckAsync(null, null, "src/Turns.cs", "src/Untold.cs")).Read;
        Assert.Equal(CodeFileStates.Generated, read.Files["src/Turns.cs"].State);
        Assert.NotEqual(CodeFileStates.Generated, read.Files["src/Untold.cs"].State);

        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        Assert.Equal(["src/Turns.cs", "src/Untold.cs"], changes.Files);
        Assert.Empty(changes.Nodes);
        Assert.Equal(
            [new CodeUncomparedFile("src/Turns.cs", "kept out as generated code"), new CodeUncomparedFile("src/Untold.cs", "kept out as generated code at the base")],
            changes.Uncompared);
    }

    /// <summary>
    /// The changes list only what the graph lists - nothing its exclude leaves out - and a file past the retired
    /// whatever its size: what it declared there is read and held against what it does now.
    /// </summary>
    [Fact]
    public async Task TheService_ListsOnlyWhatTheGraphLists_AndComparesAFileWhateverItsSizeAtTheBase()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [GlobPattern.Parse("gen/**")], null, ExcludeGenerated: false, CodebaseGraphShape.DefaultMapTokens));
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("gen/Made.cs", "public static class Made\n{\n}\n");
        tree.Write("src/Shrinks.cs", "public static class Shrinks\n{\n" + string.Concat(Enumerable.Repeat("    // a comment that makes the file too large\n", 5)) + "    public static int One() => 1;\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var based = await tree.HeadAsync();
        tree.Write("gen/Made.cs", "public static class Made\n{\n    public static int One() => 1;\n}\n");
        tree.Write("src/Shrinks.cs", "public static class Shrinks\n{\n    public static int One() => 2;\n}\n");
        await tree.SyncAsync();
        var read = (await tree.CheckAsync(null, null)).Read;

        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        Assert.Equal(["src/Shrinks.cs"], changes.Files);
        Assert.Contains(changes.Nodes, node => node.Qualified == "Shrinks.One");
        Assert.Empty(changes.Uncompared);
    }

    [Fact]
    public async Task TheGitClient_TellsABlobsSize_WithoutReadingIt_AndNoneForWhatIsNoBlob()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(("a.txt", "hello\n"));
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:a.txt")).Trim();
        var commit = await tree.HeadAsync();

        var sizes = await tree.Harness.GitClient.ReadBlobSizesAsync(tree.Tree, [blob, new string('0', 40), commit], _token);

        Assert.Equal([6L, null, null], sizes);
        Assert.Empty(await tree.Harness.GitClient.ReadBlobSizesAsync(tree.Tree, [], _token));
    }

    [Fact]
    public async Task TheService_ComparesAnAgentsWorktree_WithItsBase()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(("src/A.cs", "public static class A\n{\n    public static int One() => 1;\n}\n"));
        var based = await tree.HeadAsync();
        var worktree = await tree.WorktreeAsync("impl");
        CodebaseGraphTree.WriteIn(worktree, "src/A.cs", "public static class A\n{\n    public static int One() => 2;\n}\n");
        await tree.SyncViewAsync("impl", worktree);
        var read = (await tree.CheckAsync("impl", worktree, "src/A.cs")).Read;

        var changes = await tree.Service.ChangesAsync(tree.Request("impl", worktree), read, based, _token);

        var node = Assert.Single(changes.Nodes);
        Assert.Equal(("A.One", CodeChanges.Changed), (node.Qualified, node.Change));
    }

    [Fact]
    public async Task TheService_RefusesABaseTheRepositoryDoesNotHold()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(("src/A.cs", "public static class A\n{\n}\n"));
        var read = (await tree.CheckAsync(null, null)).Read;

        var refused = await Assert.ThrowsAsync<HarnessException>(() => tree.Service.ChangesAsync(tree.Request(), read, new string('0', 40), _token));

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
    }

    [Fact]
    public void TheBaseChangeFirstComparesWith_IsAnAgentsRecorded_OrTheRunsStartCommit()
    {
        var flow = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: orient\n    type: orient\n");
        var run = FlowRunContext.Of("run", flow, startCommit: "start");
        var agent = new AgentRecord { Kind = AgentRecord.KindName, Name = "a", Orchestrator = "run", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, State = AgentStates.Live, Base = "agentbase" };

        Assert.Equal("agentbase", FlowGraphSyncs.ChangesBase(agent, run.StartCommit));
        Assert.Equal("start", FlowGraphSyncs.ChangesBase(agent with { Access = AgentRecord.AccessRead }, run.StartCommit));
        Assert.Equal("start", FlowGraphSyncs.ChangesBase(null, run.StartCommit));
        Assert.Null(FlowGraphSyncs.ChangesBase(agent with { Base = null }, run.StartCommit));
        Assert.Null(FlowGraphSyncs.ChangesBase(null, FlowRunContext.Of("run", flow).StartCommit));
    }

    /// <summary>
    /// A file's change given by its sides is told whole, whatever kept them: by its declarations, and by the file itself
    /// for what no declaration holds - so no changed line is told by neither. Lines outside every declaration are told
    /// beside what its declarations changed, and so is a declaration that moved as it was, which is told as no change -
    /// inside one that changed too, whose own lines alone are its; a blank line beside a declaration, or how the lines
    /// end, is the file's layout alone.
    /// </summary>
    [Fact]
    public async Task TheSidesOfAFile_AreToldWhole_ByItsDeclarationsAndByTheFileItself()
    {
        const string Two = "using System;\n\npublic static class Two\n{\n    public static int One() => 1;\n    public static int Other() => 2;\n}\n";
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();

        async Task<string> ToldAsync(string path, string? before, string? after)
        {
            var file = Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides(path, Held(kept, before), Held(kept, after))], reach: false, _token)).Files);

            Assert.Equal((path, null, false), (file.Path, file.Uncompared, file.OwnMayBeOthers));
            Assert.Empty(file.MayBeOthers);
            return string.Join(", ", file.Nodes.Select(node => $"{node.Change} {node.Qualified}").Append(file.Own is { } own ? $"{own.Change} file: {own.Kind}" : "no more"));
        }

        Task<string> EditedAsync(string from, string to)
        {
            Assert.Contains(from, Two, StringComparison.Ordinal);
            return ToldAsync("src/Two.cs", Two, Two.Replace(from, to, StringComparison.Ordinal));
        }

        Assert.Equal("changed Two.One, no more", await EditedAsync("=> 1;", "=> 10;"));
        Assert.Equal("changed file: outside", await EditedAsync("using System;", "using System.IO;"));
        Assert.Equal("changed file: outside", await EditedAsync("using System;\n", string.Empty));
        Assert.Equal("changed Two.One, changed file: outside", await ToldAsync("src/Two.cs", Two, Two.Replace("using System;", "using System.IO;", StringComparison.Ordinal).Replace("=> 1;", "=> 10;", StringComparison.Ordinal)));
        Assert.Equal("changed file: outside", await EditedAsync("public static class Two", "// Two of them.\npublic static class Two"));
        Assert.Equal("changed file: outside", await EditedAsync("    public static int One() => 1;\n    public static int Other() => 2;\n", "    public static int Other() => 2;\n    public static int One() => 1;\n"));
        Assert.Equal("changed Two, changed file: outside", await EditedAsync("static class Two\n{\n    public static int One() => 1;\n    public static int Other() => 2;\n", "static partial class Two\n{\n    public static int Other() => 2;\n    public static int One() => 1;\n"));
        Assert.Equal("changed file: outside", await ToldAsync("src/Two.cs", $"using System.IO;\n{Two}", $"using System.IO;\n\n{Two}"));
        Assert.Equal("changed file: layout", await EditedAsync("using System;\n\n", "using System;\n\n\n"));
        Assert.Equal("changed file: layout", await ToldAsync("src/Two.cs", Two, Two + "\n"));
        Assert.Equal("changed file: layout", await ToldAsync("src/Two.cs", Two, "\n" + Two));
        Assert.Equal("changed file: layout", await ToldAsync("src/Two.cs", Two + "// The end.\n", Two + "// The end.\n\n"));
        Assert.Equal("changed file: layout", await ToldAsync("src/Two.cs", Two, Two.Replace("\n", "\r\n", StringComparison.Ordinal)));
        Assert.Equal("changed file: layout", await ToldAsync("notes.txt", "a note\n", "a note\r\n"));
        Assert.Equal("added Two, added Two.One, added Two.Other, added file: whole", await ToldAsync("src/Two.cs", null, Two));
        Assert.Equal("removed Two, removed Two.One, removed Two.Other, removed file: whole", await ToldAsync("src/Two.cs", Two, null));
        Assert.Equal("changed file: undeclared", await ToldAsync("notes.txt", "a note\n", "a longer note\n"));
        Assert.Equal("removed file: whole", await ToldAsync("notes.txt", "a note\n", null));
        Assert.Equal("changed file: binary", await ToldAsync("data.bin", "\0one\0", "\0two\0"));
        Assert.Equal("added file: binary", await ToldAsync("data.bin", null, "\0one\0"));
        Assert.Equal("no more", await ToldAsync("src/Two.cs", Two, Two));
        Assert.Equal("no more", await ToldAsync("src/Two.cs", null, null));
    }

    /// <summary>
    /// A line of what a file's top does outside its declarations is held by the declaration that stands for that top, in
    /// each language that has one, by the one rule a change is told by: so a change of it is told by that declaration and
    /// never also as lines of the file no declaration holds - nor is a change of a declaration beside it, or of a
    /// component's template. Where nothing stands for the top, as in C++, such a line is the file's own.
    /// </summary>
    [Theory]
    [InlineData("src/Program.cs", "Run(1);\nRun(2);\nclass A { }\nclass B { }\n", "Run(2)", "Run(3)", "changed csharp:src/Program.cs:Program.<Main>$(string[]), no more")]
    [InlineData("src/Program.cs", "Run(1);\nRun(2);\nclass A { }\nclass B { }\n", "class B", "sealed class B", "changed csharp:B, no more")]
    [InlineData("app.js", "start(1);\nfunction start() {}\nstart(2);\n", "start(2)", "start(3)", "changed javascript:app.js.(module), no more")]
    [InlineData("app.py", "start(1)\ndef start(): pass\nstart(2)\n", "start(2)", "start(3)", "changed python:app.py.(module), no more")]
    [InlineData("app.py", "start(1)\ndef start(): pass\nstart(2)\n", "pass", "return", "changed python:app.start, no more")]
    [InlineData("Cart.vue", Component, "track(2)", "track(3)", "changed vue:Cart.vue.(module), no more")]
    [InlineData("Cart.vue", Component, "add() {", "add(it) {", "changed vue:Cart.vue.add, no more")]
    [InlineData("Cart.vue", Component, "one", "two", "changed vue:Cart.vue, no more")]
    [InlineData("src/size.cpp", "#include <vector>\n\nint size() { return 1; }\n", "<vector>", "<list>", "changed file: outside")]
    public async Task ALineOfAFilesTop_IsToldByWhatStandsForTheTop_AndIsTheFilesOwnWhereNothingDoes(string path, string text, string written, string instead, string told)
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();

        Assert.Contains(written, text, StringComparison.Ordinal);

        var file = Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides(path, Held(kept, text), Held(kept, text.Replace(written, instead, StringComparison.Ordinal)))], reach: false, _token)).Files);

        Assert.Null(file.Uncompared);
        Assert.Equal(told, string.Join(", ", file.Nodes.Select(node => $"{node.Change} {node.Id}").Append(file.Own is { } own ? $"{own.Change} file: {own.Kind}" : "no more")));
    }

    /// <summary>
    /// A file no graph of the run lists is named as changed by whether each side holds a file, and the same bytes: none is
    /// read. Its text is read only where another changed it too, neither as it was nor alike, and only to tell whose the
    /// change is: nobody's known where a side is no text, is not there, or cannot be told apart from the other's.
    /// </summary>
    [Fact]
    public async Task AFileNoGraphLists_IsToldByItsPath_AndItsTextReadOnlyWhereAnotherChangedItToo()
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();
        var read = new List<char>();

        // One that says each time it is asked for, and has nothing.
        CodeFileSide Absent(char digest) => new CodeFileSide.Copied(new string(digest, 64), _ =>
        {
            read.Add(digest);
            return Task.FromResult<(string?, string?)>((null, "it is not there"));
        });

        // One another process may write, copied as it is read.
        CodeFileSide Copied(string text)
        {
            var held = Assert.IsType<CodeFileSide.Bytes>(Held(kept, text));
            return new CodeFileSide.Copied(held.Digest, _ => Task.FromResult<(string?, string?)>((held.At, null)));
        }

        tree.Write("gen/Made.cs", "one\ntwo\nthree\n");
        var blob = new CodeFileSide.Blob((await tree.RunGitAsync("hash-object", "-w", "gen/Made.cs")).Trim());
        var (one, two) = (Absent('1'), Absent('2'));

        async Task<bool> MayBeOthersAsync(CodeFileSide before, CodeFileSide after, CodeFileSide other)
            => Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("gen/Made.cs", before, after) { Other = other }], reach: false, _token)).Files).OwnMayBeOthers;

        async Task<(string, string)?> OwnAsync(CodeFileSide before, CodeFileSide after)
            => Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("gen/Made.cs", before, after)], reach: true, _token)).Files).Own;

        Assert.Equal((CodeChanges.Changed, CodeFileChanges.Unlisted), await OwnAsync(one, two));
        Assert.Equal((CodeChanges.Added, CodeFileChanges.Unlisted), await OwnAsync(CodeFileSide.Nothing, one));
        Assert.Equal((CodeChanges.Removed, CodeFileChanges.Unlisted), await OwnAsync(one, CodeFileSide.Nothing));
        Assert.Null(await OwnAsync(one, one));
        Assert.True(await MayBeOthersAsync(one, two, two));
        Assert.False(await MayBeOthersAsync(one, two, one));
        Assert.True(await MayBeOthersAsync(one, two, CodeFileSide.Nothing));
        Assert.True(await MayBeOthersAsync(CodeFileSide.Nothing, one, two));
        Assert.False(await MayBeOthersAsync(one, CodeFileSide.Nothing, two));
        Assert.Empty(read);
        Assert.True(await MayBeOthersAsync(one, two, new CodeFileSide.Unread("it could not be read")));
        Assert.Equal("1", string.Concat(read));

        // Nor is the other read once what the change made is found no text.
        read.Clear();
        Assert.True(await MayBeOthersAsync(blob, two, Absent('3')));
        Assert.Equal("2", string.Concat(read));

        read.Clear();
        Assert.True(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), Absent('3')));
        Assert.Equal("3", string.Concat(read));
        Assert.False(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), Copied("one\ntwo\nTHREE\n")));
        Assert.False(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nTHREE\n"), Copied("one\ntwo\nTHREE\n")));
        Assert.False(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), blob));
        Assert.True(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), Copied("uno\ntwo\nTHREE\n")));
        Assert.True(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), Copied("ONE\ntwo\nTHREE\n")));
        Assert.True(await MayBeOthersAsync(blob, Copied("ONE\ntwo\nthree\n"), Copied("one\ntwo\nthree\n\0")));
        Assert.True(await MayBeOthersAsync(blob, Copied("\0ONE\ntwo\nthree\n"), Copied("one\ntwo\nTHREE\n")));
        Assert.True(await MayBeOthersAsync(new CodeFileSide.Blob(new string('0', 40)), Copied("ONE\ntwo\nthree\n"), Copied("one\ntwo\nTHREE\n")));

        // A blob that is not there was no file of no line, as the other is.
        Assert.True(await MayBeOthersAsync(new CodeFileSide.Blob(new string('0', 40)), Copied("ONE\ntwo\nthree\n"), Copied(string.Empty)));
    }

    /// <summary>
    /// However large a blob of a file no graph lists is, its text is read where it tells whose a change is: one as large as
    /// a part is read of a file git writes it to, and never with the rest. Where git cannot write one, that file's change
    /// alone is nobody's known.
    /// </summary>
    [Fact]
    public async Task ALargeBlobOfAFileNoGraphLists_IsReadFromAFile_AndOneThatCannotBeCostsNoOther()
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();
        tree.Write("gen/large.txt", "one\ntwo\nthree\n");
        tree.Write("gen/small.txt", "un\ndeux\ntrois\n");
        var (large, small) = ((await tree.RunGitAsync("hash-object", "-w", "gen/large.txt")).Trim(), (await tree.RunGitAsync("hash-object", "-w", "gen/small.txt")).Trim());
        var (together, unpacked) = (new List<string>(), new List<string>());
        var fails = false;
        tree.WithGit(new InterceptingGitClient(tree.Harness.GitClient)
        {
            BeforeReadBlobs = together.AddRange,
            AfterReadBlobSizes = (blobs, sizes) => [.. blobs.Select((blob, at) => blob == large ? CodebaseGraphService.BaseBlobsTogether : sizes[at])],
            UnpackFailure = blob =>
            {
                unpacked.Add(blob);
                return fails ? DssHarness.Core.Git.GitFailure.Of("git is gone.") : null;
            },
        });

        CodeFileSides[] Sides(string other = "one\ntwo\nTHREE\n")
            =>
            [
                new CodeFileSides("gen/large.txt", new CodeFileSide.Blob(large), Held(kept, "ONE\ntwo\nthree\n")) { Other = Held(kept, other) },
                new CodeFileSides("gen/small.txt", new CodeFileSide.Blob(small), Held(kept, "UN\ndeux\ntrois\n")) { Other = Held(kept, "un\ndeux\nTROIS\n") },
            ];

        async Task<IEnumerable<(string, bool)>> MayBeOthersAsync(string other = "one\ntwo\nTHREE\n")
            => (await tree.Service.CompareAsync(tree.Request(), Sides(other), reach: false, _token)).Files.Select(file => (file.Path, file.OwnMayBeOthers));

        Assert.Equal([("gen/large.txt", false), ("gen/small.txt", false)], await MayBeOthersAsync());
        Assert.Equal([small], together);
        Assert.Equal([large], unpacked);

        fails = true;

        Assert.Equal([("gen/large.txt", true), ("gen/small.txt", false)], await MayBeOthersAsync());

        // What could not be read was no file of no line, as the other is.
        Assert.Equal([("gen/large.txt", true), ("gen/small.txt", false)], await MayBeOthersAsync(string.Empty));
    }

    /// <summary>
    /// A side that was not read - its bytes not kept, gone, other than were weighed, a blob the repository does not hold,
    /// text made something that is no text, or generated code kept out - makes the file one that was not compared, said of
    /// the side it is, and tells nothing as changed or as unchanged.
    /// </summary>
    [Fact]
    public async Task ASideThatWasNotRead_MakesItsFileOneThatWasNotCompared_WithWhy()
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();
        var code = Held(kept, "public static class A\n{\n}\n");
        var moved = Assert.IsType<CodeFileSide.Bytes>(Held(kept, "public static class A\n{\n    // was\n}\n"));
        File.WriteAllText(moved.At, "public static class A\n{\n    // is\n}\n");

        async Task<string?> WhyAsync(CodeFileSide before, CodeFileSide after)
        {
            var file = Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/A.cs", before, after)], reach: true, _token)).Files);

            Assert.Empty(file.Nodes);
            Assert.Null(file.Own);
            return file.Uncompared;
        }

        Assert.Equal("as it was before the change, no copy was kept", await WhyAsync(new CodeFileSide.Unread("no copy was kept"), code));
        Assert.Equal("as it was before the change, no copy was kept", await WhyAsync(new CodeFileSide.Unread("no copy was kept"), CodeFileSide.Nothing));
        Assert.Equal("as it was before the change, its blob could not be read", await WhyAsync(new CodeFileSide.Blob(new string('0', 40)), code));
        Assert.Equal("as the change made it, it holds other content now than when it was weighed", await WhyAsync(code, moved));
        Assert.Equal("as the change made it, it is no longer there", await WhyAsync(code, new CodeFileSide.Bytes(Path.Combine(kept.Path, "absent"), new string('1', 64))));
        Assert.Equal(
            "as the change made it, it could not be copied",
            await WhyAsync(code, new CodeFileSide.Copied(new string('1', 64), _ => Task.FromResult<(string?, string?)>((null, "it could not be copied")))));
        Assert.Equal("as the change made it, kept out as generated code", await WhyAsync(code, Held(kept, "// <auto-generated/>\npublic static class A\n{\n}\n")));
        Assert.StartsWith("as the change made it, ", await WhyAsync(code, Held(kept, "\0\0")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Where another changed the file too, what is not proved to stand apart from what it made may be either's: each
    /// declaration both changed, alike or not, and the file's own change where both changed that - whether or not either
    /// declares anything; each declaration both added, and the file where both did; each both took out, and the file where
    /// both did. All of it, where a side is no text or was not read; and none of it, where the other holds what both did.
    /// </summary>
    [Fact]
    public async Task WhatIsNotProvedApartFromWhatAnotherMadeOfAFile_IsMarked()
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();

        static string Code(string use, int one, int other) => $"using {use};\n\npublic static class Two\n{{\n    public static int One() => {one};\n    public static int Other() => {other};\n}}\n";

        Task<(string MayBeOthers, bool Own)> MayBeOthersAsync(string? before, string? after, CodeFileSide other) => this.MayBeOthersAsync(tree, Held(kept, before), Held(kept, after), other);

        var (was, made) = (Code("System", 1, 1), Code("System.IO", 2, 2));

        Assert.Equal((string.Empty, false), await MayBeOthersAsync(was, made, Held(kept, was)));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(was, made, Held(kept, was.Replace("}\n", "}\n// The end.\n", StringComparison.Ordinal))));
        Assert.Equal(("Two.One", true), await MayBeOthersAsync(was, made, Held(kept, Code("System.Text", 3, 1))));
        Assert.Equal(("Two.One", false), await MayBeOthersAsync(was, made, Held(kept, Code("System", 2, 1))));
        Assert.Equal(("Two.One,Two.Other", true), await MayBeOthersAsync(was, made, Held(kept, Code("System.IO", 3, 2))));
        Assert.Equal(("Two.One,Two.Other", true), await MayBeOthersAsync(was, made, Held(kept, made)));
        Assert.Equal(("Two.One,Two.Other", true), await MayBeOthersAsync(was, made, new CodeFileSide.Unread("it could not be read")));
        Assert.Equal(("Two.One,Two.Other", true), await MayBeOthersAsync(was, made, Held(kept, "\0\0")));
        Assert.Equal(("Two.One,Two.Other", true), await MayBeOthersAsync(was, made, CodeFileSide.Nothing));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(null, was, CodeFileSide.Nothing));
        Assert.Equal(("Two,Two.One,Two.Other", true), await MayBeOthersAsync(null, was, Held(kept, was)));
        Assert.Equal(("Two,Two.One,Two.Other", true), await MayBeOthersAsync(null, was, Held(kept, made)));
        Assert.Equal((string.Empty, true), await MayBeOthersAsync(null, was, Held(kept, "// Another.\n")));
        Assert.Equal(("Two,Two.One,Two.Other", true), await MayBeOthersAsync(was, null, CodeFileSide.Nothing));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(was, null, Held(kept, was)));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(was, null, Held(kept, made)));
        Assert.Equal(("Two,Two.One,Two.Other", false), await MayBeOthersAsync(was, null, Held(kept, "// Another.\n")));
        Assert.Equal((string.Empty, true), await MayBeOthersAsync("// One.\n", "// Two.\n", Held(kept, "// Two.\n" + was[15..])));
        Assert.Equal((string.Empty, true), await MayBeOthersAsync("// One.\n", "// Two.\n", Held(kept, "// Three.\n" + was[15..])));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync("// One.\n// Of them.\n", "// Two.\n// Of them.\n", Held(kept, "// One.\n// Of them.\n" + was[15..])));
        Assert.Equal(("Two,Two.One,Two.Other", true), await MayBeOthersAsync(was, "// Two.\n", Held(kept, "// Two.\n")));
        Assert.Equal(("Two,Two.One,Two.Other", true), await MayBeOthersAsync(was, "// Two.\n", Held(kept, "// Three.\n")));
        Assert.Equal((string.Empty, true), await MayBeOthersAsync("// One.\n", "// Two.\n", Held(kept, "// Two.\r\n")));
        Assert.Equal((string.Empty, true), await MayBeOthersAsync("// One.\n", "// One.\r\n", Held(kept, "// Two.\n")));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync("// One.\n", "// One.\r\n", Held(kept, "// One.\n")));
    }

    /// <summary>
    /// A changed declaration is the change's own where one piece at least of its own lines stands apart from all the other
    /// made of them, whatever else of them both changed, and is held to the other's of its name, wherever that stands: it
    /// is not where every piece is one both made, alike or not, though a third's edit of it makes the two differ. A
    /// declaration inside it is no part of it, and says nothing of it.
    /// </summary>
    [Fact]
    public async Task AChangedDeclaration_IsTheChangesOwn_WhereOnePieceOfItStandsApart()
    {
        using var kept = new TempDirectory();
        using var tree = await SidesTreeAsync();

        static string Sum(int first, int last) => $"    public static int Sum(int more)\n    {{\n        var first = {first};\n        var middle = more;\n        var last = {last};\n        return first + middle + last;\n    }}\n";
        static string Code(params string[] members) => $"public static class Two\n{{\n{string.Concat(members)}}}\n";
        static string Inner(string based, int made) => $"    public sealed class Inner : {based}\n    {{\n        public int Made() => {made};\n    }}\n";
        static string Grown(bool first, string after = "") => Inner("A", 1).Replace(
            "        public int Made() => 1;\n",
            first ? "        public int Extra() => 3;\n        public int Made() => 1;\n" : $"        public int Made() => 1;\n        public int Extra() => 3;\n{after}",
            StringComparison.Ordinal);

        const string Other = "    public static int Other() => 0;\n";

        Task<(string MayBeOthers, bool Own)> MayBeOthersAsync(string before, string after, string other) => this.MayBeOthersAsync(tree, Held(kept, before), Held(kept, after), Held(kept, other));

        // Each piece of it alike, though a third's edit of another piece makes the two differ.
        Assert.Equal(("Two.Sum", false), await MayBeOthersAsync(Code(Sum(1, 1)), Code(Sum(2, 1)), Code(Sum(2, 2))));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(Code(Sum(1, 1)), Code(Sum(2, 1)), Code(Sum(1, 2))));

        // One of two pieces alike, and the other its own, or on top of the other's.
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(Code(Sum(1, 1)), Code(Sum(2, 2)), Code(Sum(2, 1))));
        Assert.Equal(("Two.Sum", false), await MayBeOthersAsync(Code(Sum(1, 1)), Code(Sum(2, 2)), Code(Sum(2, 3))));

        // Moved by the one or the other, and by both.
        Assert.Equal(("Two.Sum", false), await MayBeOthersAsync(Code(Sum(1, 1), Other), Code(Sum(2, 1), Other), Code(Other, Sum(2, 1))));
        Assert.Equal((string.Empty, false), await MayBeOthersAsync(Code(Sum(1, 1), Other), Code(Sum(2, 1), Other), Code(Other, Sum(1, 1))));
        Assert.Equal("Two.Sum", (await MayBeOthersAsync(Code(Sum(1, 1), Other), Code(Other, Sum(2, 1)), Code(Sum(2, 1), Other))).MayBeOthers);
        Assert.Equal("Two.Sum", (await MayBeOthersAsync(Code(Sum(1, 1), Other), Code(Other, Sum(2, 1)), Code(Other, Sum(2, 1)))).MayBeOthers);

        // Added by both at different places, alike or not, and by the one alone.
        Assert.Equal("Two.Sum", (await MayBeOthersAsync(Code(Other), Code(Other, Sum(1, 1)), Code(Sum(1, 1), Other))).MayBeOthers);
        Assert.Equal("Two.Sum", (await MayBeOthersAsync(Code(Other), Code(Other, Sum(1, 1)), Code(Sum(2, 2), Other))).MayBeOthers);
        Assert.Equal(string.Empty, (await MayBeOthersAsync(Code(Other), Code(Other, Sum(1, 1)), Code(Other, Inner("A", 1)))).MayBeOthers);

        // What one declares inside it.
        Assert.Equal("Two.Inner", (await MayBeOthersAsync(Code(Inner("A", 1)), Code(Inner("B", 2)), Code(Inner("B", 1)))).MayBeOthers);
        Assert.Equal("Two.Inner.Made", (await MayBeOthersAsync(Code(Inner("A", 1)), Code(Inner("B", 2)), Code(Inner("A", 2)))).MayBeOthers);

        // One both declare inside it, each at its own place, is no piece of it: its own line beside the one's stands apart.
        Assert.Equal("Two.Inner.Extra", (await MayBeOthersAsync(Code(Inner("A", 1)), Code(Grown(first: false, "        // Its own line.\n")), Code(Grown(first: true)))).MayBeOthers);
    }

    /// <summary>What of the change of a source file may be another's: its declarations by their names, and its own.</summary>
    private async Task<(string MayBeOthers, bool Own)> MayBeOthersAsync(CodebaseGraphTree tree, CodeFileSide before, CodeFileSide after, CodeFileSide other)
    {
        var file = Assert.Single((await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/Two.cs", before, after) { Other = other }], reach: false, _token)).Files);

        return (string.Join(",", file.Nodes.Where(node => file.MayBeOthers.Contains(node.Id)).Select(node => node.Qualified)), file.OwnMayBeOthers);
    }

    /// <summary>
    /// What changes changed was before them is told of all of them together by the tree's own graph with each file put
    /// back as it was, held to the graph as it is: just what the tree's views before and after them say
    /// (<see cref="CodebaseAffected.Before"/>), made by this build, with every file compared and every declaration told among
    /// its changes - and nothing of that graph is written. It is the same in a process begun again, and by it the graph
    /// follows what was taken out to what reached it, which no view holds any more.
    /// </summary>
    [Fact]
    public async Task WhatChangesChangedWasBefore_IsToldAsTheViewsSayIt_AndNothingOfItIsWritten()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Base.cs", "public class Base\n{\n    public virtual int Size() => 1;\n}\n"),
            ("src/Child.cs", "public class Child : Base\n{\n    public override int Size() => Helper.Two();\n}\n"),
            ("src/Helper.cs", "public static class Helper\n{\n    public static int Two() => 2;\n}\n"),
            ("src/Mover.cs", "public static class Mover\n{\n    public static int Go() => Helper.Two();\n}\n"),
            ("src/User.cs", "public static class User\n{\n    public static int Use(Child child) => child.Size() + Mover.Go();\n}\n"));
        string[] paths = ["src/Child.cs", "src/Mover.cs", "src/Moved.cs", "src/New.cs"];
        var blobs = new Dictionary<string, string>
        {
            ["src/Child.cs"] = (await tree.RunGitAsync("rev-parse", "HEAD:src/Child.cs")).Trim(),
            ["src/Mover.cs"] = (await tree.RunGitAsync("rev-parse", "HEAD:src/Mover.cs")).Trim(),
        };
        var before = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        tree.Write("src/Child.cs", "public class Child : Base\n{\n}\n");
        tree.Write("src/New.cs", "public static class New\n{\n    public static int Use(Child child) => child.Size();\n}\n");
        File.Move(Path.Combine(tree.Tree, "src", "Mover.cs"), Path.Combine(tree.Tree, "src", "Moved.cs"));
        await tree.SyncAsync();
        var (symbols, extracts) = (File.ReadAllBytes(tree.LookupsFile), tree.Extracts());
        CodeFileSides[] sides =
        [
            .. paths.Select(path =>
            {
                var file = Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar));

                return new CodeFileSides(
                    path,
                    blobs.TryGetValue(path, out var blob) ? new CodeFileSide.Blob(blob) : CodeFileSide.Nothing,
                    File.Exists(file) ? new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))) : CodeFileSide.Nothing);
            }),
        ];

        var compared = await tree.Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var again = await tree.Restarted().Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];

        Assert.Null(compared.Unheld);
        Assert.NotNull(compared.Before);

        // What moved as it was is no change of the code, nor is a file's coming or going: each is told by what it declares, and
        // what the one taken out answered is bound to another now.
        Assert.Equal(["src/Child.cs csharp:/Repository/Child.Size()", "src/New.cs csharp:/Repository/New", "src/New.cs csharp:/Repository/New.Use(Child)", "src/User.cs csharp:/Repository/User.Use(Child)"], changes.Select(change => $"{change.Path} {change.Id}"));
        Assert.Equal(Json(CodebaseAffected.Before(before, after, changes)), Json(compared.Before));
        Assert.Equal(Json(compared.Before), Json(again.Before));
        Assert.Equal(symbols, File.ReadAllBytes(tree.LookupsFile));
        Assert.Equal(extracts, tree.Extracts());

        // What reached what was taken out is followed by what was kept; without it, the change reaches its file's text alone.
        var size = Assert.Single(changes, change => change.Id == "csharp:/Repository/Child.Size()");
        Assert.Contains("User.Use", CodebaseAffected.Of(after, changes, [compared.Before]).ReachedBy(size).Select(step => step.Name));
        Assert.Equal(["src/Child.cs"], CodebaseAffected.Of(after, changes, []).ReachedBy(size).Select(step => step.Name));

        static string Json(GraphBefore? made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// A comparison tells of the code what the code says: an edit of a comment is told as edited, and changes nothing of the
    /// code; and a part added to a type says no other head than the parts the change did not touch say, read as the tree holds
    /// them. Red where the changes are told by lines, and where the untouched part is not read.
    /// </summary>
    [Fact]
    public async Task WhatChangedOfTheCode_IsToldByTheCode_AnUntouchedPartsHeadAmongIt()
    {
        const string Helper = "public static class Helper\n{\n    public static int Two() => 2;\n}\n";
        using var kept = new TempDirectory();
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Helper.cs", Helper),
            ("src/Cart.cs", "public sealed partial class Cart : System.IDisposable\n{\n    public void Dispose() { }\n}\n"));
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/Helper.cs")).Trim();
        const string Said = "// Two of them.\npublic static class Helper\n{\n    // Two.\n    public static int Two()\n        => 2;\n}\n";
        const string Part = "public sealed partial class Cart\n{\n    public int Total() => 1;\n}\n";
        tree.Write("src/Helper.cs", Said);
        tree.Write("src/Cart.Total.cs", Part);
        await tree.SyncAsync();

        var compared = await tree.Service.CompareAsync(
            tree.Request(),
            [new CodeFileSides("src/Helper.cs", new CodeFileSide.Blob(blob), Held(kept, Said)), new CodeFileSides("src/Cart.Total.cs", CodeFileSide.Nothing, Held(kept, Part))],
            reach: true,
            _token);

        Assert.Null(compared.Unheld);
        Assert.Contains(compared.Files.Single(file => file.Path == "src/Helper.cs").Nodes, node => node.Qualified == "Helper.Two");
        Assert.Equal([new GraphAffecting("src/Cart.Total.cs") { Id = "csharp:/Repository/Cart.Total()", Part = GraphAffecting.Own }], compared.Before!.Changes.Select(was => was.Change));
    }

    /// <summary>
    /// A using directive changed in one file chooses the test whose call the compiler binds to another method by it, in a file the change never touched, and not one whose call it binds as it did: what is read is each
    /// binding before and after, never the name the directive brings.
    /// </summary>
    [Fact]
    public async Task AUsingDirectiveChanged_ChoosesTheTestTheCompilerBindsOtherwise()
    {
        using var kept = new TempDirectory();
        const string Makes = "using N;\n\npublic static class Makes\n{\n    public static One Make() => null;\n    public static int Size() => 1;\n}\n";
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Ones.cs", "namespace N\n{\n    public class One { }\n}\n\nnamespace M\n{\n    public class One { }\n}\n"),
            ("src/Makes.cs", Makes),
            ("src/Takes.cs", "public static class Takes\n{\n    public static int Take(N.One one) => 1;\n    public static int Take(M.One one) => 2;\n}\n"),
            ("src/MakesTests.cs", "public class MakesTests\n{\n    [Fact] public void Takes_One() => Takes.Take(Makes.Make());\n\n    [Fact] public void Sizes() => Makes.Size();\n}\n"));
        tree.Project(CodebaseGraphTree.RepositoryProject, new MsbuildProject { Packages = ["xunit.v3"] });
        await tree.SyncAsync();
        var side = new CodeFileSides("src/Makes.cs", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/Makes.cs")).Trim()), Held(kept, Makes.Replace("using N;", "using M;", StringComparison.Ordinal)));
        tree.Write("src/Makes.cs", Makes.Replace("using N;", "using M;", StringComparison.Ordinal));
        await tree.SyncAsync();

        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var compared = await tree.Service.CompareAsync(tree.Request(), [side], reach: true, _token);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];

        Assert.Null(compared.Unheld);
        Assert.Contains("csharp:/Repository/MakesTests.Takes_One()", changes.Select(change => change.Id));
        Assert.DoesNotContain("csharp:/Repository/MakesTests.Sizes()", changes.Select(change => change.Id));
        Assert.Equal(["MakesTests.Takes_One"], CodebaseAffected.Of(after, changes, [compared.Before!]).Tests.Select(test => test.Qualified));
    }

    /// <summary>
    /// A member a change takes out reaches what called it in a file the change never touched, as its compiler bound it before:
    /// a member that hid a base's, an overload the code called where a wider one answers now, on a value whose type the code says
    /// or on a lambda's parameter - never a call of a member of the same name on a value of another type, a lambda's parameter's
    /// among them, nor one of the base's. Red where the files no change touched are read before it as they are after.
    /// </summary>
    [Fact]
    public async Task AMemberAChangeTookOut_ReachesWhatCalledItInAnUntouchedFile_AsItsCompilerBoundItBefore()
    {
        using var kept = new TempDirectory();
        const string Child = "public class Child : Base\n{\n    public new int Size() => 5;\n}\n";
        const string Sums = "public static class Sums\n{\n    public static int Of(object one) => 1;\n    public static int Of(int one) => 2;\n    public static int By(int one) => 3;\n}\n";
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Base.cs", "public class Base\n{\n    public int Size() => 1;\n}\n"),
            ("src/Child.cs", Child),
            ("src/Other.cs", "public class Other\n{\n    public int Size() => 7;\n}\n"),
            ("src/Sums.cs", Sums),
            ("src/User.cs", """
                using System;

                public static class User
                {
                    public static int OfChild(Child child) => child.Size();

                    public static int OfBase(Base one) => one.Size();

                    public static int OfOther(Other other) => other.Size();

                    public static int EachChild() => Child(one => one.Size());

                    public static int EachOther() => Other(one => one.Size());

                    public static int Overload() => Sums.Of(3);

                    public static int Renewed() => Sums.By(4);

                    private static int Child(Func<Child, int> get) => get(new Child());

                    private static int Other(Func<Other, int> get) => get(new Other());
                }

                """.ReplaceLineEndings("\n")));
        var sides = new List<CodeFileSides>();

        foreach (var (path, made) in new[]
        {
            ("src/Child.cs", Child.Replace("    public new int Size() => 5;\n", string.Empty, StringComparison.Ordinal)),
            ("src/Sums.cs", Sums.Replace("    public static int Of(int one) => 2;\n", string.Empty, StringComparison.Ordinal).Replace("By(int one)", "By(long one)", StringComparison.Ordinal)),
        })
        {
            sides.Add(new CodeFileSides(path, new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim()), Held(kept, made)));
            tree.Write(path, made);
        }

        await tree.SyncAsync();
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var compared = await tree.Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];
        var affected = CodebaseAffected.Of(after, changes, [compared.Before!]);

        Assert.Null(compared.Unheld);

        // The premise: no call of the one gone is in what the tree's compiler binds now.
        Assert.Empty(after.PartsOf("csharp:/Repository/Child.Size()"));

        Assert.Equal(["User.EachChild", "User.OfChild"], Callers("Child.Size"));
        Assert.Equal(["User.Overload"], Callers("Sums.Of"));

        // What the change put in the place of one it took out is called now by what called that one before: each reaches it.
        Assert.Equal(["added User.Renewed", "removed User.Renewed"], compared.Files.SelectMany(file => file.Nodes).Where(node => node.Qualified == "Sums.By")
            .Select(node => $"{node.Change} {string.Join(',', Reached(node))}").Order(StringComparer.Ordinal));

        // The members of User whose code, or a lambda's they hold, a change of a declaration of one name reaches.
        string[] Callers(string qualified)
            => [.. compared.Files.SelectMany(file => file.Nodes).Where(node => node.Qualified == qualified).SelectMany(Reached).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        IEnumerable<string> Reached(CodeChangedNode node)
            => affected.ReachedBy(changes.Single(change => change.Id == node.Id))
                .Select(step => step.Name)
                .Where(name => name.StartsWith("User.", StringComparison.Ordinal))
                .Select(name => string.Join('.', name.Split('.').Take(2)))
                .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// A side of a change is read with the settings the tree's own file was read with - what pytest collects tests by, which its
    /// configuration says, for a Python file - as this process last linked the tree, or as its records say in one begun again:
    /// what the changes changed was before them is told by views alike the tree's, so a test only that naming names, which a
    /// change took out, is one as it was.
    /// </summary>
    [Fact]
    public async Task ASideOfAChange_IsReadWithTheSettingsTheTreesFileWasReadWith()
    {
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("pytest.ini", "[pytest]\npython_files = check_*.py\npython_functions = check\n"),
            ("cart.py", "def total():\n    return 1\n"),
            ("check_cart.py", "from cart import total\n\n\ndef check_total():\n    assert total()\n\n\ncheck_more = CASES[0]\n"));
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:check_cart.py")).Trim();
        var before = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        tree.Write("check_cart.py", "from cart import total\n\n\ndef check_total():\n    assert total()\n");
        await tree.SyncAsync();
        var file = Path.Combine(tree.Tree, "check_cart.py");
        CodeFileSides[] sides = [new CodeFileSides("check_cart.py", new CodeFileSide.Blob(blob), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))))];

        var compared = await tree.Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var again = await tree.Restarted().Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];

        Assert.Contains(changes, change => change.Id == "python:check_cart.check_more");
        Assert.True(before.PartsOf("python:check_cart.check_more") is [{ Node.Test: true }]);

        // No checker binds the tree here, which is said of the side too.
        Assert.Equal("python", Assert.Single(compared.Before!.Lacking!).Lack.Language);
        Assert.Equal(Json(CodebaseAffected.Before(before, after, changes) with { Lacking = null }), Json(compared.Before with { Lacking = null }));
        Assert.Equal(Json(compared.Before), Json(again.Before));

        static string Json(GraphBefore? made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// What changes changed was before them is told between their files as they were compared - as they were and as the
    /// changes made them - whatever the tree holds of those files since: here it holds a method again that the change took
    /// out once its sides were read, and what reached that method is followed all the same. Red where the view after the
    /// changes is the tree's own.
    /// </summary>
    [Fact]
    public async Task WhatChangesChangedWasBefore_IsToldOfTheirComparedSides_WhateverTheTreeHoldsSince()
    {
        const string Child = "public class Child : Base\n{\n    public override int Size() => Helper.Two();\n}\n";
        const string Made = "public class Child : Base\n{\n}\n";
        using var kept = new TempDirectory();
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Base.cs", "public class Base\n{\n    public virtual int Size() => 1;\n}\n"),
            ("src/Child.cs", Child),
            ("src/Helper.cs", "public static class Helper\n{\n    public static int Two() => 2;\n}\n"),
            ("src/User.cs", "public static class User\n{\n    public static int Use(Child child) => child.Size();\n}\n"));
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/Child.cs")).Trim();
        var before = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        tree.Write("src/Child.cs", Made);
        await tree.SyncAsync();
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);

        // The tree holds the file as it was again, after its sides were read.
        tree.Write("src/Child.cs", Child);
        var compared = await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/Child.cs", new CodeFileSide.Blob(blob), Held(kept, Made))], reach: true, _token);
        List<GraphAffecting> changes = [.. compared.Before!.Changes.Select(was => was.Change)];
        var size = Assert.Single(changes, change => change.Id == "csharp:/Repository/Child.Size()");

        Assert.Null(compared.Unheld);
        Assert.Equal(Json(CodebaseAffected.Before(before, after, changes)), Json(compared.Before));
        Assert.Contains("User.Use", CodebaseAffected.Of(after, changes, [compared.Before!]).ReachedBy(size).Select(step => step.Name));

        static string Json(GraphBefore? made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// Each side of a change is read under the build units the tree's graph names its file's declarations under - a C# file's
    /// under the assembly its project's build compiles it into - so what a compare tells is the graph's own node, as this
    /// process holds the graph and as its records say in one begun again: a change of each of two types of one full name in two
    /// assemblies reaches its own project's tests alone; a file taken out is named under the assembly of the project whose
    /// folder held it, and one added - in a project the change adds too - under the assembly whose build compiles it now; one
    /// two projects compile is read under each of their assemblies, each a change of its own. Red where a side is read
    /// alone: no declaration it tells is a node of the graph.
    /// </summary>
    [Fact]
    public async Task EachSideOfAChange_IsNamedUnderTheAssemblyItsFileIsBuiltInto_SoEachOfTwoTypesOfOneNameReachesItsOwnTestsAlone()
    {
        static string Prices(int value) => $"public static class Prices\n{{\n    public static int Of() => {value};\n}}\n";
        static string Money(int value) => $"public static class Money\n{{\n    public static int Of() => {value};\n}}\n";
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Retail/Retail.csproj", new MsbuildProject { Included = ["../Shared/Money.cs"] });
        tree.Project("src/Wholesale/Wholesale.csproj", new MsbuildProject { Included = ["../Shared/Money.cs"] });
        tree.Project("tests/Retail.Tests/Retail.Tests.csproj", new MsbuildProject { References = ["../../src/Retail/Retail.csproj"], Packages = ["xunit.v3"] });
        tree.Project("tests/Wholesale.Tests/Wholesale.Tests.csproj", new MsbuildProject { References = ["../../src/Wholesale/Wholesale.csproj"], Packages = ["xunit.v3"] });
        tree.Write("src/Retail/Prices.cs", Prices(1));
        tree.Write("src/Retail/Gone.cs", "public static class Gone\n{\n    public static int Go() => Prices.Of();\n}\n");
        tree.Write("src/Wholesale/Prices.cs", Prices(2));
        tree.Write("src/Shared/Money.cs", Money(1));
        tree.Write("tests/Retail.Tests/RetailTests.cs", "public class RetailTests\n{\n    [Fact] public void Priced() => Prices.Of();\n}\n");
        tree.Write("tests/Wholesale.Tests/WholesaleTests.cs", "public class WholesaleTests\n{\n    [Fact] public void Priced() => Prices.Of();\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        string[] paths = ["src/Outlet/Outlet.cs", "src/Retail/Gone.cs", "src/Retail/Prices.cs", "src/Shared/Money.cs", "src/Wholesale/Fresh.cs", "src/Wholesale/Prices.cs"];
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in paths.Where(path => File.Exists(Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar)))))
        {
            blobs[path] = (await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim();
        }

        tree.Write("src/Retail/Prices.cs", Prices(10));
        tree.Write("src/Wholesale/Prices.cs", Prices(20));
        tree.Write("src/Shared/Money.cs", Money(2));
        tree.Write("src/Wholesale/Fresh.cs", "public static class Fresh\n{\n    public static int Go() => Prices.Of();\n}\n");
        File.Delete(Path.Combine(tree.Tree, "src", "Retail", "Gone.cs"));
        tree.Project("src/Outlet/Outlet.csproj");
        tree.Write("src/Outlet/Outlet.cs", "public static class Outlet\n{\n    public static int Go() => 3;\n}\n");
        await tree.SyncAsync();
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        CodeFileSides[] sides =
        [
            .. paths.Select(path =>
            {
                var file = Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar));

                return new CodeFileSides(
                    path,
                    blobs.TryGetValue(path, out var blob) ? new CodeFileSide.Blob(blob) : CodeFileSide.Nothing,
                    File.Exists(file) ? new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))) : CodeFileSide.Nothing);
            }),
        ];

        var compared = await tree.Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        var again = await tree.Restarted().Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        var retail = new GraphAffecting("src/Retail/Prices.cs") { Id = "csharp:/Retail/Prices.Of()" };
        var wholesale = new GraphAffecting("src/Wholesale/Prices.cs") { Id = "csharp:/Wholesale/Prices.Of()" };

        Assert.Null(compared.Unheld);
        Assert.All(compared.Files, file => Assert.Null(file.Uncompared));
        Assert.Equal(
            [
                ("csharp:/Outlet/Outlet", CodeChanges.Added),
                ("csharp:/Outlet/Outlet.Go()", CodeChanges.Added),
                ("csharp:/Retail/Gone", CodeChanges.Removed),
                ("csharp:/Retail/Gone.Go()", CodeChanges.Removed),
                ("csharp:/Retail/Money.Of()", CodeChanges.Changed),
                ("csharp:/Retail/Prices.Of()", CodeChanges.Changed),
                ("csharp:/Wholesale/Fresh", CodeChanges.Added),
                ("csharp:/Wholesale/Fresh.Go()", CodeChanges.Added),
                ("csharp:/Wholesale/Money.Of()", CodeChanges.Changed),
                ("csharp:/Wholesale/Prices.Of()", CodeChanges.Changed),
            ],
            compared.Files.SelectMany(file => file.Nodes).Select(node => (node.Id, node.Change)).OrderBy(node => node.Id, StringComparer.Ordinal));
        Assert.Equal(Json(compared.Before), Json(again.Before));
        Assert.Equal(["csharp:/Retail.Tests/RetailTests.Priced()"], AffectedTree.Named(CodebaseAffected.Of(after, [retail], [compared.Before!]).Tests));
        Assert.Equal(["csharp:/Wholesale.Tests/WholesaleTests.Priced()"], AffectedTree.Named(CodebaseAffected.Of(after, [wholesale], [compared.Before!]).Tests));

        static string Json(GraphBefore? made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// A side's call is named only among what the assemblies its file's build sees declare, as its compiler binds it - its own
    /// and those its build references, as the records of the last bind say: where its project compiles against what is not
    /// seen - an assembly given by its path - so its folder keeps it from no code of the tree, a call to one of two types of one
    /// full name in two assemblies, which the change takes out - of a file of the assembly that declares it, and of one of an
    /// assembly that references that one - reaches the tests of its own assembly's type alone, and a change of the other's type
    /// none of them. Red where a side's call is named among every declaration of its name, or among its own assembly's alone.
    /// </summary>
    [Fact]
    public async Task ASidesCall_IsNamedOnlyAmongWhatTheAssembliesItsBuildSeesDeclare_SoItReachesItsOwnAssemblysTypesTestsAlone()
    {
        static string Prices(int value) => $"public static class Prices\n{{\n    public static int Of() => {value};\n}}\n";
        static string Checkout(string body) => $"public static class Checkout\n{{\n    public static int Go() => {body};\n}}\n";
        static string Helper(string body) => $"public static class Helper\n{{\n    public static int Go() => {body};\n}}\n";
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Hold() => 1; } }\n"));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Retail/Retail.csproj", new MsbuildProject { Assemblies = [api] });
        tree.Project("src/Wholesale/Wholesale.csproj");
        tree.Project("tests/Retail.Tests/Retail.Tests.csproj", new MsbuildProject { References = ["../../src/Retail/Retail.csproj"], Packages = ["xunit.v3"], Assemblies = [api] });
        tree.Project("tests/Wholesale.Tests/Wholesale.Tests.csproj", new MsbuildProject { References = ["../../src/Wholesale/Wholesale.csproj"], Packages = ["xunit.v3"] });
        tree.Write("src/Retail/Prices.cs", Prices(1));
        tree.Write("src/Retail/Checkout.cs", Checkout("Prices.Of()"));
        tree.Write("src/Wholesale/Prices.cs", Prices(2));
        tree.Write("tests/Retail.Tests/Helper.cs", Helper("Prices.Of()"));
        tree.Write("tests/Retail.Tests/RetailTests.cs", "public class RetailTests\n{\n    [Fact] public void Checked() => Checkout.Go();\n\n    [Fact] public void Helped() => Helper.Go();\n}\n");
        tree.Write("tests/Wholesale.Tests/WholesaleTests.cs", "public class WholesaleTests\n{\n    [Fact] public void Priced() => Prices.Of();\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        string[] paths = ["src/Retail/Checkout.cs", "src/Retail/Prices.cs", "src/Wholesale/Prices.cs", "tests/Retail.Tests/Helper.cs"];
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            blobs[path] = (await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim();
        }

        tree.Write("src/Retail/Checkout.cs", Checkout("0"));
        tree.Write("tests/Retail.Tests/Helper.cs", Helper("0"));
        tree.Write("src/Retail/Prices.cs", Prices(10));
        tree.Write("src/Wholesale/Prices.cs", Prices(20));
        await tree.SyncAsync();
        var after = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        CodeFileSides[] sides =
        [
            .. paths.Select(path =>
            {
                var file = Path.Combine(tree.Tree, path.Replace('/', Path.DirectorySeparatorChar));

                return new CodeFileSides(path, new CodeFileSide.Blob(blobs[path]), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))));
            }),
        ];

        var compared = await tree.Service.CompareAsync(tree.Request(), sides, reach: true, _token);
        var retail = new GraphAffecting("src/Retail/Prices.cs") { Id = "csharp:/Retail/Prices.Of()" };
        var wholesale = new GraphAffecting("src/Wholesale/Prices.cs") { Id = "csharp:/Wholesale/Prices.Of()" };

        Assert.Null(compared.Unheld);
        Assert.All(compared.Files, file => Assert.Null(file.Uncompared));
        Assert.Equal(
            ["csharp:/Retail.Tests/RetailTests.Checked()", "csharp:/Retail.Tests/RetailTests.Helped()"],
            AffectedTree.Named(CodebaseAffected.Of(after, [retail], [compared.Before!]).Tests));
        Assert.Equal(["csharp:/Wholesale.Tests/WholesaleTests.Priced()"], AffectedTree.Named(CodebaseAffected.Of(after, [wholesale], [compared.Before!]).Tests));
    }

    /// <summary>
    /// A side whose build units are not known is not read, for what it declares cannot be named as the graph names it - never
    /// a guess: a file added in a project no sync has read, whose record of what its build compiles is not written, and one
    /// that no project of a tree that holds projects compiles or holds in its folder, are not compared, each with why - so
    /// what each changed is in doubt. A file of a tree that holds no project is read alone, as its bind reads it.
    /// </summary>
    [Fact]
    public async Task ASideWhoseBuildUnitsAreNotKnown_IsNotRead_AndItsFileNotCompared_WithWhy()
    {
        const string Outlet = "public static class Outlet\n{\n    public static int Go() => 1;\n}\n";
        using var kept = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Shop/Shop.csproj");
        tree.Write("src/Shop/Prices.cs", "public static class Prices\n{\n    public static int Of() => 1;\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        using var bare = await SidesTreeAsync();
        bare.Write("src/Prices.cs", "public static class Prices\n{\n    public static int Of() => 1;\n}\n");
        await bare.CommitAsync();
        await bare.SyncAsync();
        var project = new CodeFileSides("src/Outlet/Outlet.csproj", CodeFileSide.Nothing, Held(kept, new MsbuildProject().Text));
        var added = new CodeFileSides("src/Outlet/Outlet.cs", CodeFileSide.Nothing, Held(kept, Outlet));
        var loose = new CodeFileSides("tools/Loose.cs", CodeFileSide.Nothing, Held(kept, Outlet.Replace("Outlet", "Loose", StringComparison.Ordinal)));

        var told = await tree.Service.CompareAsync(tree.Request(), [project, added, loose], reach: true, _token);
        var alone = await bare.Service.CompareAsync(bare.Request(), [added], reach: true, _token);

        Assert.Equal(
            [
                ("src/Outlet/Outlet.cs", CodeFileSides.AfterUnread("the build units its code is compiled into are not known: the project 'src/Outlet/Outlet.csproj' holds it in its folder, and has no record of what its build compiles: no sync has read it")),
                ("tools/Loose.cs", CodeFileSides.AfterUnread("the build units its code is compiled into are not known: no build of a project's record compiles it, and no project holds it in its folder")),
            ],
            told.Files.Where(file => file.Uncompared is not null).Select(file => (file.Path, file.Uncompared!)));
        Assert.Null(alone.Unheld);
        Assert.Equal(
            [("csharp:Outlet", CodeChanges.Added), ("csharp:Outlet.Go()", CodeChanges.Added)],
            Assert.Single(alone.Files).Nodes.Select(node => (node.Id, node.Change)));
    }

    /// <summary>
    /// A file added below a folder its project's builds write to - its <c>bin</c> or its <c>obj</c> - or below a folder whose
    /// name begins with a dot is none of that project's, whose build's default globs leave it out: no other project holding
    /// it, the build units its code is compiled into are not known, so it is not compared, with why; one added in a plain
    /// folder below the project's, and one in a folder of a dot of a project below that folder, are read under their own
    /// projects' assemblies. Red where such a folder's file is named under the project's assembly, or a dot above a project
    /// keeps its own files from it.
    /// </summary>
    [Fact]
    public async Task AFileAddedBelowItsProjectsOutputOrADotFolder_IsNoneOfThatProjects_AndOneInAPlainFolderIs()
    {
        const string Untold = "the build units its code is compiled into are not known: no build of a project's record compiles it, and no project holds it in its folder";
        using var kept = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Shop/Shop.csproj");
        tree.Project("src/Shop/.tools/Kit/Kit.csproj");
        tree.Write("src/Shop/Prices.cs", "public static class Prices\n{\n    public static int Of() => 1;\n}\n");
        tree.Write("src/Shop/.tools/Kit/Tool.cs", "public static class Tool\n{\n    public static int Of() => 1;\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        CodeFileSides Added(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);

            return new(path, CodeFileSide.Nothing, Held(kept, $"public static class {name}\n{{\n    public static int Go() => 1;\n}}\n"));
        }

        var told = await tree.Service.CompareAsync(
            tree.Request(),
            [Added("src/Shop/.cache/Dot.cs"), Added("src/Shop/.tools/Kit/Deep/Kept.cs"), Added("src/Shop/Deep/Fresh.cs"), Added("src/Shop/bin/Stale.cs"), Added("src/Shop/obj/Made.cs")],
            reach: true,
            _token);

        Assert.Null(told.Unheld);
        Assert.Equal(
            [
                ("src/Shop/.cache/Dot.cs", CodeFileSides.AfterUnread(Untold)),
                ("src/Shop/bin/Stale.cs", CodeFileSides.AfterUnread(Untold)),
                ("src/Shop/obj/Made.cs", CodeFileSides.AfterUnread(Untold)),
            ],
            told.Files.Where(file => file.Uncompared is not null).Select(file => (file.Path, file.Uncompared!)).OrderBy(file => file.Path, StringComparer.Ordinal));
        Assert.Equal(
            [
                ("csharp:/Kit/Kept", CodeChanges.Added),
                ("csharp:/Kit/Kept.Go()", CodeChanges.Added),
                ("csharp:/Shop/Fresh", CodeChanges.Added),
                ("csharp:/Shop/Fresh.Go()", CodeChanges.Added),
            ],
            told.Files.Where(file => file.Uncompared is null).SelectMany(file => file.Nodes).Select(node => (node.Id, node.Change)).OrderBy(node => node.Id, StringComparer.Ordinal));
    }

    /// <summary>
    /// What changes changed was before them is told of the tree as the sync before it links it, never as the store holds it
    /// after: an extract there that does not read - here the bound extract of the file whose test the change reaches, in a
    /// process that holds no link of the graph, whose sync changes nothing - is made again by that sync, so what reached the
    /// change is told as it is where the extract reads, the extract reads again after, and nothing is said. Red where the
    /// tree is read back from the store after the sync, which takes that file for one holding nothing: its test is missed.
    /// </summary>
    [Fact]
    public async Task WhatChangesChangedWasBefore_IsToldOfTheTreeAsItsSyncLinksIt_AnExtractThatDoesNotReadMadeAgain()
    {
        const string Made = "public class Child : Base\n{\n}\n";
        using var kept = new TempDirectory();
        using var tree = await CodebaseContextPackTests.TreeAsync(
            ("src/Base.cs", "public class Base\n{\n    public virtual int Size() => 1;\n}\n"),
            ("src/Child.cs", "public class Child : Base\n{\n    public override int Size() => Helper.Two();\n}\n"),
            ("src/Helper.cs", "public static class Helper\n{\n    public static int Two() => 2;\n}\n"),
            ("src/User.cs", "public static class User\n{\n    public static int Use(Child child) => child.Size();\n}\n"));
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/Child.cs")).Trim();
        CodeFileSides[] sides = [new CodeFileSides("src/Child.cs", new CodeFileSide.Blob(blob), Held(kept, Made))];
        var told = Json((await tree.Restarted().Service.CompareAsync(tree.Request(), sides, reach: true, _token)).Before);

        // What the change took out was reached by what the file whose extract is made not to read declares.
        Assert.Contains("User.Use", told, StringComparison.Ordinal);

        var extract = tree.Run.GraphExtractFile(tree.Manifest().Files["src/User.cs"].Extract!);
        CodebaseGraphTree.Unread(extract);

        var compared = await tree.Restarted().Service.CompareAsync(tree.Request(), sides, reach: true, _token);

        Assert.Null(compared.Unheld);
        Assert.Equal(told, Json(compared.Before));
        Assert.NotNull(tree.Store.ReadGraphExtract(extract, out var unread, out _));
        Assert.Null(unread);
        Assert.DoesNotContain(Path.GetFileName(extract), tree.Harness.StandardError.ToString(), StringComparison.Ordinal);
        tree.Output.DidNotReceive().Warn(Arg.Any<string>(), Arg.Is<string>(said => said.Contains(extract, StringComparison.Ordinal)));

        static string Json(GraphBefore? made) => System.Text.Json.JsonSerializer.Serialize(made, DssHarness.Core.FileSystem.JsonStateFile.Options);
    }

    /// <summary>
    /// What a batch changed was before it is told in work linear in the view and in the batch, with no term of the two
    /// together - the sync of the view, its two links in memory, and the telling between them: the walk, the places and
    /// steps it tells, the edges it looks at and what each view is asked - held by the steps it counts, never by a clock:
    /// views of n, 2n and 3n files with one batch, batches of n, 2n and 3n changes in one view, and a
    /// batch grown alike in a view twice as large. The view is a chain of classes, each calling the next, and each change
    /// takes a method out of its file, so every batch is linked again. Each operation of an ordered list or set is one step
    /// (<see cref="DssHarness.Core.Work.Operation"/>): the files of one name - every class's <c>Go</c> - are a list as long as
    /// the view, whose search is one operation however deep its halves go, so it is the operations that are linear.
    /// </summary>
    [Fact]
    public async Task WhatABatchChangedWasBefore_IsToldInWorkLinearInTheViewAndInTheBatch()
    {
        List<CodebaseGraphTree> trees = [];

        try
        {
            // The first compare of a process pays once for what it loads.
            _ = await DssHarness.Core.Work.CountedAsync(await ComparingAsync(50, 5));

            var views = new Dictionary<int, Func<Task>>();
            var batches = new Dictionary<int, Func<Task>>();

            foreach (var size in new[] { 1, 2, 3 })
            {
                views[100 * size] = await ComparingAsync(100 * size, 10);
                batches[10 * size] = await ComparingAsync(100, 10 * size);
            }

            var (ten, twenty) = (await ComparingAsync(200, 10), await ComparingAsync(200, 20));

            _ = await LinearWork.HoldsAsync(view => views[view], 100, operations: true);
            var grown = await LinearWork.HoldsAsync(batch => batches[batch], 10, operations: true);

            Assert.Equal(grown[1] - grown[0], await DssHarness.Core.Work.CountedAsync(twenty, operations: true) - await DssHarness.Core.Work.CountedAsync(ten, operations: true));
        }
        finally
        {
            foreach (var tree in trees)
            {
                tree.Dispose();
            }
        }

        // A synced view of a chain of classes, and the compare of a batch that takes a method out of each of its first files.
        async Task<Func<Task>> ComparingAsync(int view, int batch)
        {
            static string Text(int at, int view, bool gone)
                => $"public static class C{at}\n{{\n    public static int Go() => C{(at + 1) % view}.Go() + 1;\n"
                    + (gone ? $"    public static int Gone{at}() => C{(at + 2) % view}.Go();\n" : string.Empty)
                    + "}\n";

            var tree = await CodebaseContextPackTests.TreeAsync([.. Enumerable.Range(0, view).Select(at => ($"src/C{at}.cs", Text(at, view, gone: true)))]);
            trees.Add(tree);
            List<CodeFileSides> sides = [];

            for (var at = 0; at < batch; at++)
            {
                var path = $"src/C{at}.cs";
                var blob = (await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim();
                tree.Write(path, Text(at, view, gone: false));
                var written = Path.Combine(tree.Tree, "src", $"C{at}.cs");
                sides.Add(new CodeFileSides(path, new CodeFileSide.Blob(blob), new CodeFileSide.Bytes(written, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(written)))));
            }

            var request = tree.Request();
            return async () => Assert.NotNull((await tree.Service.CompareAsync(request, sides, reach: true, _token)).Before);
        }
    }

    /// <summary>
    /// What changes changed was before them, where the sync it is told by fails on a record that could not be read, is said
    /// with what failed alone - never that nothing was changed, for the changes stand and are told. Red where the refusal's
    /// whole message is said.
    /// </summary>
    [Fact]
    public async Task WhatChangesChangedWasBefore_WhereItsSyncFails_IsSaidWithWhatFailedAlone()
    {
        const string Two = "public static class Two\n{\n    public static int One() => 1;\n}\n";
        using var kept = new TempDirectory();
        using var tree = await CodebaseContextPackTests.TreeAsync(("src/Two.cs", Two));
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        tree.Write("src/Two.cs", Two + "\n");
        await tree.SyncAsync();
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] as string == tree.Run.GraphManifestFile)
            {
                throw new IOException("the disk is unwell");
            }
        };

        var compared = await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/Two.cs", Held(kept, Two), Held(kept, Two.Replace("=> 1;", "=> 2;", StringComparison.Ordinal)))], reach: true, _token);
        watch.Before = null;

        Assert.Null(compared.Before);
        Assert.Equal($"'{tree.Run.GraphManifestFile}', {OrchestrationStore.GraphManifestKind}, could not be read: the disk is unwell", compared.Unheld);
        Assert.Equal(["Two.One"], Assert.Single(compared.Files).Nodes.Select(node => node.Qualified));
    }

    /// <summary>
    /// What changes changed was before them is asked of a graph the run has: none is made where it has none, which is said,
    /// and the changes stand. Where it is not asked, or no file a graph lists was compared, nothing is synced; a change of
    /// any file a graph lists is told, though it took nothing out - one that is not text put back as it was too.
    /// </summary>
    [Fact]
    public async Task WhatChangesChangedWasBefore_MakesNoGraph_AndSyncsNothingUnasked()
    {
        const string Two = "public static class Two\n{\n    public static int One() => 1;\n}\n";
        using var kept = new TempDirectory();
        using var unsynced = await SidesTreeAsync();
        using var synced = await CodebaseContextPackTests.TreeAsync(("src/Two.cs", Two));
        var taken = new CodeFileSides("src/Gone.cs", Held(kept, Two.Replace("Two", "Gone", StringComparison.Ordinal)), CodeFileSide.Nothing);
        var changed = new CodeFileSides("src/Two.cs", Held(kept, Two), Held(kept, Two.Replace("=> 1;", "=> 2;", StringComparison.Ordinal)));
        var unlisted = new CodeFileSides($"{HarnessLayout.SecretSlots[0]}/key", Held(kept, "TOKEN=1\n"), Held(kept, "TOKEN=2\n"));
        var lines = synced.SyncLines().Count;

        var none = await unsynced.Service.CompareAsync(unsynced.Request(), [taken], reach: true, _token);
        var unasked = await synced.Service.CompareAsync(synced.Request(), [taken], reach: false, _token);
        var unread = await synced.Service.CompareAsync(synced.Request(), [unlisted], reach: true, _token);

        Assert.Equal(((GraphBefore?)null, "the run has no codebase graph"), (none.Before, none.Unheld));
        Assert.Equal(["Gone", "Gone.One"], Assert.Single(none.Files).Nodes.Select(node => node.Qualified));
        Assert.False(File.Exists(unsynced.Run.GraphManifestFile));
        Assert.Equal(((GraphBefore?)null, (string?)null), (unasked.Before, unasked.Unheld));
        Assert.Equal(((GraphBefore?)null, (string?)null), (unread.Before, unread.Unheld));
        Assert.Equal((CodeChanges.Changed, CodeFileChanges.Unlisted), Assert.Single(unread.Files).Own);
        Assert.Equal(lines, synced.SyncLines().Count);

        var binary = new CodeFileSides("data/blob.bin", Held(kept, "\0one"), Held(kept, "\0two"));
        var told = await synced.Service.CompareAsync(synced.Request(), [changed, binary], reach: true, _token);

        Assert.Null(told.Unheld);
        Assert.NotNull(told.Before);
        Assert.Equal((CodeChanges.Changed, CodeFileChanges.Binary), told.Files[1].Own);
        Assert.Equal(
            [new GraphAffecting("src/Two.cs") { Id = "csharp:/Repository/Two.One()", Part = GraphAffecting.Own }, new GraphAffecting("data/blob.bin")],
            told.Before.Changes.Select(was => was.Change));
    }

    /// <summary>
    /// A tree no graph was made of, read by every implementation of this build, that lists nothing under gen and keeps generated
    /// code out. It holds no C# project on purpose: its rows tell declarations, which a file's own reading gives whether or not
    /// a build compiles it, and assert nothing a C# file links to.
    /// </summary>
    private static async Task<CodebaseGraphTree> SidesTreeAsync()
        => (await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [GlobPattern.Parse("gen/**")], null, ExcludeGenerated: true, CodebaseGraphShape.DefaultMapTokens)))
            .Over([.. CodeGraphExtractors.OfThisBuild.All]);

    /// <summary>A side that holds <paramref name="text"/> in a file of <paramref name="kept"/>, as it was weighed; no file where there is none.</summary>
    private static CodeFileSide Held(TempDirectory kept, string? text)
    {
        if (text is null)
        {
            return CodeFileSide.Nothing;
        }

        var file = Path.Combine(kept.Path, Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, text);
        return new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file)));
    }

    private static FileExtract Extract(params (string Id, string Kind, int Start, int End, string? Parent, string Digest)[] nodes)
        => new([.. nodes.Select(node => new ExtractNode(node.Id, node.Kind, node.Id, node.Id, node.Start, node.End, node.Id) { Parent = node.Parent is null ? null : QualifiedName.Of(node.Parent), Digest = node.Digest })]);
}
