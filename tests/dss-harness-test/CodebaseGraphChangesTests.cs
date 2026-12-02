using DssHarness.Core.Codebase;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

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

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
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

    private static FileExtract Extract(params (string Id, string Kind, int Start, int End, string? Parent, string Digest)[] nodes)
        => new([.. nodes.Select(node => new ExtractNode(node.Id, node.Kind, node.Id, node.Id, node.Start, node.End, node.Id) { Parent = node.Parent is null ? null : QualifiedName.Of(node.Parent), Digest = node.Digest })]);
}
