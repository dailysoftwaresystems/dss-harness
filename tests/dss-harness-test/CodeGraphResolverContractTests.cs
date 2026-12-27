using System.Collections.Immutable;
using DssHarness.Core;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The rules of the contract every language's resolver binds by (<see cref="ICodeGraphResolver"/>), held by the graph's
/// service and not by each provider (<see cref="CodeGraphResolvers.BindAsync"/>): what a resolver leaves out, gives wrong or
/// fails on is bound to nothing with why, never linked by a name, and asked again at the next sync; and each project it reads
/// is prepared by the service, what ran handed it.
/// </summary>
public sealed class CodeGraphResolverContractTests
{
    /// <summary>
    /// How many nodes make the toy type <paramref name="type"/> - a toy <c>call</c> of a type, which its resolver binds to the
    /// type, links as the instantiation a call bound to a type is, never as a call (no caller of the type): what these rows
    /// count a binding by.
    /// </summary>
    private static int Made(CodebaseGraphQueries queries, string type)
        => queries.Related(type, GraphRelations.References, 1).Count;

    /// <summary>
    /// A resolver that tells generators says which files it tells them from, and one that tells none says none: the two answers of the contract that go
    /// together, held of every resolver there is. Red where one tells some and says nothing of the files, whose changes would then move no
    /// telling; or where a language that tells none has every file of a tree read as one a telling reads.
    /// </summary>
    [Fact]
    public void AResolverThatTellsGenerators_SaysOfWhichFiles_AndOneThatTellsNoneSaysNone()
    {
        var resolvers = new[] { typeof(ICodeGraphResolver).Assembly, typeof(DssHarness.Core.Codebase.Languages.CSharpResolver).Assembly, typeof(CodeGraphResolverContractTests).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } && typeof(ICodeGraphResolver).IsAssignableFrom(type) && type.Namespace?.StartsWith("DssHarness.", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Contains(typeof(DssHarness.Core.Codebase.Languages.CSharpResolver), resolvers);
        Assert.Contains(typeof(DssHarness.Core.Codebase.Languages.DartResolver), resolvers);
        Assert.All(resolvers, type => Assert.True(Says(type, nameof(ICodeGraphResolver.GeneratingAsync)) == Says(type, nameof(ICodeGraphResolver.TellsOfGenerators)), type.FullName));

        // Whether the type answers the member itself, not by the contract's own answer.
        static bool Says(Type type, string member)
        {
            var map = type.GetInterfaceMap(typeof(ICodeGraphResolver));
            return map.InterfaceMethods.Zip(map.TargetMethods).Single(pair => pair.First.Name == member).Second.DeclaringType != typeof(ICodeGraphResolver);
        }
    }

    /// <summary>
    /// The generators each project's build runs are each resolver's to tell, asked by the service before it links the tree
    /// (<see cref="ICodeGraphResolver.GeneratingAsync"/>): handed the tree - its own root, never another checkout's -, its files, and
    /// what its last telling answered with what changed since: a first sync tells every project, one after it hands back what
    /// the resolver answered - which keeps what it was made from, so the resolver finds what moved since it - and only the
    /// paths that changed, so no project is told again for what did not move, whatever its judgement read again; a sync whose
    /// bind of the resolver failed hands it none (<see cref="CodeGraphBinding.Failed"/>), so it tells every project, and the
    /// next hands back what that answered. An agent's view is told whole at its first sync, though it is linked from the
    /// base's: its projects' builds read their own restores, so the base's telling is never its.
    /// </summary>
    [Fact]
    public async Task TheGeneratorsAProjectsBuildRuns_AreAskedOfEachResolver_PerChange_BeforeTheTreeIsLinked()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var telling = new Telling(new ToyResolver([]));
        tree.Resolving(telling);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/other.toy", "class Other\n");
        tree.Write("docs/notes.md", "# Notes\n");
        await tree.CommitAsync();

        await tree.SyncAsync();

        var first = telling.Asked[0];
        var asked = telling.Asked.Count;
        Assert.All(telling.Asked, each => Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree.Tree)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(each.Root))));
        Assert.Null(first.Told);
        Assert.Contains("src/kept.toy", first.Files);

        telling.Judging = new CodeGraphJudgement(["src/app.toyproj"]);
        tree.Write("src/other.toy", "class Other\ncall Kept\n");
        await tree.SyncAsync();

        var next = telling.Asked[asked];
        Assert.Same(telling.Answered[asked - 1], next.Told);
        Assert.Contains("src/other.toy", next.Changed);
        Assert.DoesNotContain("docs/notes.md", next.Changed);
        Assert.False(next.Comparing);

        telling.Judging = null;
        telling.Fails = "the toolchain is gone";
        asked = telling.Asked.Count;
        tree.Write("src/other.toy", "class Other\n");
        await tree.SyncAsync();

        Assert.Null(telling.Asked[asked].Told);
        Assert.Empty(telling.Asked[asked].Changed);

        telling.Fails = null;
        asked = telling.Asked.Count;
        tree.Write("src/other.toy", "class Other\ncall Kept\n");
        await tree.SyncAsync();

        Assert.Same(telling.Answered[asked - 1], telling.Asked[asked].Told);

        var worktree = await tree.WorktreeAsync("impl");
        asked = telling.Asked.Count;
        await tree.SyncViewAsync("impl", worktree);

        var view = telling.Asked[asked];
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(worktree)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(view.Root)));
        Assert.Null(view.Told);
    }

    /// <summary>
    /// A file of a resolver's language it gives no binding of, and one whose binding its checks refuse, is bound to nothing,
    /// marked with why - neither linked by the names it writes - while the files it binds are kept as it bound them.
    /// </summary>
    [Fact]
    public async Task AFileItsResolverGivesNoBindingOf_OrOneItsChecksRefuse_IsBoundToNothing_WithWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Shaped(new ToyResolver([]), answer => answer
            .Where(file => file.Key != "src/omitted.toy")
            .ToDictionary(file => file.Key, file => file.Key == "src/refused.toy" ? file.Value with { Extract = file.Value.Extract with { Bound = false } } : file.Value, StringComparer.Ordinal)));
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/omitted.toy", "class Omitted\ncall Kept\n");
        tree.Write("src/refused.toy", "class Refused\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Empty(queries.UnreadOf(queries.Card("toy:Kept")));
        Assert.Equal(["src/omitted.toy is bound by no build: its resolver gave no binding of it"], queries.UnreadOf(queries.Card("toy:Omitted")));
        Assert.StartsWith("src/refused.toy is bound by no build: its resolver's binding of it is refused: ", Assert.Single(queries.UnreadOf(queries.Card("toy:Refused"))), StringComparison.Ordinal);
        Assert.Equal(0, Made(queries, "toy:Kept"));
    }

    /// <summary>
    /// What a resolver says a project's own code reaches is held to its checks as a file's binding is: one that names nothing
    /// is refused, so the project reaches nothing sure by it, names no file it is read of, and is marked with why. Red where it
    /// is kept as it was given.
    /// </summary>
    [Fact]
    public async Task WhatAResolverSaysAProjectsOwnCodeReaches_NamingNothing_IsRefused_AndItsProjectMarkedWithWhy()
    {
        using var tree = await ReachingAsync(new ExtractBuilt("toy", [" "], ["src/made.toy"]));

        var built = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("src/app.csproj")!.Built!;

        Assert.Empty(built.Reaches);
        Assert.Empty(built.Files);
        Assert.Equal([(1, CodeGraphResolverMarks.Unbound, "its resolver's binding of it is refused: it reaches what is no node of the repository's")], built.Dynamic!.Select(mark => (mark.Line, mark.Kind, mark.Why)));
    }

    /// <summary>
    /// A side of a comparison that holds a project's file otherwise than the tree does holds what the tree's says its own code
    /// reaches, where its resolver's binding of the version says nothing of it: no step from what that code reaches is told gone
    /// with the change. Red where the side holds the project's file as its implementation read it alone.
    /// </summary>
    [Fact]
    public async Task ASideThatHoldsAProjectsFileOtherwise_HoldsWhatTheTreesSaysItsOwnCodeReaches()
    {
        using var tree = await ReachingAsync(new ExtractBuilt("toy", ["toy:Kept"], []));
        using var temp = new TempDirectory();
        var kept = Holding(temp.WriteFile("kept", "class Kept\ndef Go\ncall Other\n"));
        var project = Holding(temp.WriteFile("project", new MsbuildProject { Exe = true }.Text));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.Contains(queries.ReferencesTo("toy:Kept", GraphRelations.Edges(GraphRelations.Users)), reference => reference.Holder.Id == queries.ExtractOf("src/app.csproj")!.Project);

        var compared = await tree.Service.CompareAsync(
            tree.Request(),
            [
                new CodeFileSides("src/app.csproj", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/app.csproj")).Trim()), project),
                new CodeFileSides("src/kept.toy", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/kept.toy")).Trim()), kept),
            ],
            reach: true,
            TestContext.Current.CancellationToken);

        Assert.Null(compared.Unheld);
        Assert.Contains(compared.Files.SelectMany(file => file.Nodes), node => node.Id == "toy:Kept.Go");
        Assert.Empty(compared.Before!.Steps);

        static CodeFileSide.Bytes Holding(string file) => new(file, FileContentHash.Of(File.ReadAllBytes(file)));
    }

    /// <summary>
    /// What a resolver says a project's own code reaches, tagged in the service's own space - one that names no language, or one
    /// that names a resolver's -, is refused as a file's binding so tagged is: the project reaches nothing sure by it, names no
    /// file, is marked with why, and is let go as a failure lets it go - never filed as a project some resolver's failure let
    /// go by the resolver's own words, never a sync that dies reading the tag. Red where a project's tag is taken unchecked.
    /// </summary>
    [Theory]
    [InlineData("failed:")]
    [InlineData("failed:x")]
    [InlineData("failed:toy:x")]
    public async Task WhatAResolverSaysAProjectsOwnCodeReaches_TaggedInTheServicesOwnSpace_IsRefused_AndItsProjectMarkedWithWhy(string tag)
    {
        using var tree = await ReachingAsync(new ExtractBuilt("toy", ["toy:Kept"], ["src/kept.toy"]), tag);
        tree.Write("src/other.toy", "class Other\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var read = (await tree.ReadOnlyAsync())!;
        var built = (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("src/app.csproj")!.Built!;

        Assert.Empty(built.Reaches);
        Assert.Empty(built.Files);
        Assert.Equal([(1, CodeGraphResolverMarks.Unbound, $"its resolver's binding of it is refused: {CodeGraphResolvers.NotOwnProjectTag}")], built.Dynamic!.Select(mark => (mark.Line, mark.Kind, mark.Why)));
        Assert.Equal("toy", CodeGraphResolvers.FailedBy(read.Files["src/app.csproj"]));
        Assert.NotEqual(tag, CodeGraphReadings.BuiltBy(read.Files["src/app.csproj"].Settings));
    }

    /// <summary>A synced tree of two toy types and a project, whose resolver says the project's own code reaches <paramref name="built"/>, its answer tagged <paramref name="tag"/>.</summary>
    private static async Task<CodebaseGraphTree> ReachingAsync(ExtractBuilt built, string tag = "toy:own")
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over(new ToyExtractor(), new MsbuildExtractor(), new ListedExtractor());
        tree.Resolving(new Shaped(new ToyResolver([]), answer => answer
            .Append(new("src/app.csproj", new CodeGraphBoundFile(new FileExtract([]) { Built = built }, tag)))
            .ToDictionary(StringComparer.Ordinal)));
        tree.Project("src/app.csproj");
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/other.toy", "class Other\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>
    /// The graph tool's answer about a declaration only generated code declares says what its compiler could not bind of its code,
    /// which stands in no file, by its project's marks of it alone: never another declaration's, nor one of code that finds what it
    /// runs. Red where such marks are looked for by a path and lines.
    /// </summary>
    [Fact]
    public async Task ADeclarationOnlyGeneratedCodeDeclares_SaysWhatItsCompilerCouldNotBindOfIt()
    {
        var (made, other) = (CodeGraphGeneratedMember.Of("app", "M:Made.Run"), CodeGraphGeneratedMember.Of("app", "M:Made.Other"));
        using var tree = await ReachingAsync(new ExtractBuilt("toy", [made, other], [])
        {
            Edges = [new ExtractEdge(made, "toy:Kept", CodeEdgeKinds.Calls, 1), new ExtractEdge(other, "toy:Kept", CodeEdgeKinds.Calls, 1)],
            Dynamic =
            [
                new ExtractDynamic(1, "in 'Made.g.cs': the second", CodeGraphResolverMarks.InError) { Node = made },
                new ExtractDynamic(1, "in 'Made.g.cs': the first", CodeGraphResolverMarks.Unplaced) { Node = made },
                new ExtractDynamic(1, "in 'Made.g.cs': another's", CodeGraphResolverMarks.InError) { Node = other },
                new ExtractDynamic(1, "in 'Made.g.cs': a finder", "reflection") { Node = made },
            ],
        });
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["in 'Made.g.cs': the first", "in 'Made.g.cs': the second"], queries.UnreadOf(queries.Card(made)));
        Assert.Equal(["in 'Made.g.cs': another's"], queries.UnreadOf(queries.Card(other)));
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Kept")));
    }

    /// <summary>
    /// Told the change a sync by paths made, a resolver answers each file of its language the change names and each whose key
    /// moved: a file of the change it gives no binding of is bound to nothing with why, while a file it does not answer that the
    /// change does not name keeps the binding the graph holds - its call still bound - and is asked nothing. Red where a file of
    /// the change the resolver leaves out keeps what its implementation read, or where every file is asked.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_AsksItsResolverOfItsChange_AFileOfItLeftOutIsBoundToNothing_AndOneNotOfItKeepsItsBinding()
    {
        var omitting = false;
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Shaped(new ToyResolver([]), answer => omitting ? answer.Where(file => file.Key != "src/changed.toy").ToDictionary(StringComparer.Ordinal) : answer));
        tree.Write("src/kept.toy", "class Kept\ncall Changed\n");
        tree.Write("src/changed.toy", "class Changed\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        omitting = true;
        tree.Write("src/changed.toy", "class Changed\ncall Kept\ncall Kept\n");
        await tree.SyncPathsAsync("src/changed.toy");
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["src/changed.toy is bound by no build: its resolver gave no binding of it"], queries.UnreadOf(queries.Card("toy:Changed")));
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Kept")));
        Assert.Equal(1, Made(queries, "toy:Changed"));
    }

    /// <summary>
    /// A sync that lists the whole tree tells its resolver what it changed, as one by paths does - in trees of 3, 6 and 9 files
    /// the one file written, by the process that synced before it and by one that begins after alike, and
    /// a file taken away as one written. A tree no sync bound before is told as none. Red where such a sync asks every file.
    /// </summary>
    [Fact]
    public async Task ASyncThatListsTheWholeTree_TellsItsResolverItsChangeAlone_InAProcessBegunAgainToo()
    {
        foreach (var size in new[] { 3, 6, 9 })
        {
            var recording = new Recording(new ToyResolver([]));
            using var tree = await CodebaseGraphTree.CreateAsync();
            tree.Resolving(recording);

            foreach (var at in Enumerable.Range(0, size))
            {
                tree.Write($"src/f{at}.toy", $"class F{at}\n");
            }

            await tree.CommitAsync();
            await tree.SyncAsync();
            Assert.Null(recording.Changed[^1]);

            tree.Write("src/f0.toy", "class F0\nclass More\n");
            await tree.SyncAsync();
            Assert.Equal(["src/f0.toy"], recording.Changed[^1]!);

            tree.Write("src/f1.toy", "class F1\nclass Again\n");
            await tree.Restarted().SyncAsync();
            Assert.Equal(["src/f1.toy"], recording.Changed[^1]!);

            File.Delete(Path.Combine(tree.Tree, "src", "f2.toy"));
            await tree.SyncAsync();
            Assert.Equal(["src/f2.toy"], recording.Changed[^1]!);
        }
    }

    /// <summary>
    /// A resolver keys each binding by everything it read, so a sync by paths of one file binds again each other whose key its
    /// change moved: a call of a type no file declared is bound to the declaration a file the change adds makes, though the
    /// file that calls is not of the change. Red where the toy resolver answers the files of the change alone.
    /// </summary>
    [Fact]
    public async Task ASyncByPaths_BindsAgainAFileNotOfItsChange_WhoseKeyTheChangeMoved()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([]));
        tree.Write("src/caller.toy", "class Caller\ncall Later\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        tree.Write("src/later.toy", "class Later\n");
        await tree.SyncPathsAsync("src/later.toy");
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(1, Made(queries, "toy:Later"));
    }

    /// <summary>
    /// A sync by paths that takes away the declaration a file not of its change names binds that file again, as a whole sync
    /// of the tree as it then stands binds it: the toy resolver, holding its files as its last bind left them, asks again of
    /// each file naming a node whose declaring went by the change. Red where it asks of the files of the change alone, or takes
    /// a declaration the change took away for one still there.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsTakingAwayADeclaration_BindsAgainAFileNotOfItsChangeThatNamesIt()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([]));
        tree.Write("src/caller.toy", "class Caller\ncall Later\n");
        tree.Write("src/later.toy", "class Later\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var before = (await tree.ReadOnlyAsync())!.Files["src/caller.toy"].Settings;

        tree.Write("src/later.toy", "class Sooner\n");
        await tree.SyncPathsAsync("src/later.toy");

        using var whole = await CodebaseGraphTree.CreateAsync();
        whole.Resolving(new ToyResolver([]));
        whole.Write("src/caller.toy", "class Caller\ncall Later\n");
        whole.Write("src/later.toy", "class Sooner\n");
        await whole.CommitAsync();
        await whole.SyncAsync();
        var bound = (await whole.ReadOnlyAsync())!.Files["src/caller.toy"].Settings;

        Assert.NotEqual(before, bound);
        Assert.Equal(bound, (await tree.ReadOnlyAsync())!.Files["src/caller.toy"].Settings);
    }

    /// <summary>
    /// The contract every answer is held to by the service, whichever provider gives it: a file's answer read with no compiler,
    /// and one read with it holding a reference it did not bind, are each refused, bound to nothing with why - neither linked by
    /// the names it writes.
    /// </summary>
    [Fact]
    public async Task AnAnswerReadWithNoCompiler_OrHoldingAReferenceItDidNotBind_IsBoundToNothing_WithWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Shaped(new ToyResolver([]), answer => answer.ToDictionary(
            file => file.Key,
            file => file.Key switch
            {
                "src/plain.toy" => file.Value with { Extract = file.Value.Extract with { Bound = false, References = [.. file.Value.Extract.References.Select(reference => reference with { Targets = null })] } },
                "src/half.toy" => file.Value with { Extract = file.Value.Extract with { References = [.. file.Value.Extract.References.Select(reference => reference with { Targets = null })] } },
                _ => file.Value,
            },
            StringComparer.Ordinal)));
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/plain.toy", "class Plain\ncall Kept\n");
        tree.Write("src/half.toy", "class Half\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal([$"src/plain.toy is bound by no build: its resolver's binding of it is refused: {CodeGraphResolvers.NotBound}"], queries.UnreadOf(queries.Card("toy:Plain")));
        Assert.Equal(["src/half.toy is bound by no build: its resolver's binding of it is refused: a reference to 'Kept' is bound by no compiler, and the extract is read with one"], queries.UnreadOf(queries.Card("toy:Half")));
        Assert.Equal(0, Made(queries, "toy:Kept"));
    }

    /// <summary>
    /// A resolver that fails as it runs binds each file of its language to nothing, with what it said - none linked by a name
    /// and the sync not ended - and, though no file changes, is asked again at the next sync: a failure is never kept as the
    /// answer.
    /// </summary>
    [Fact]
    public async Task AResolverThatFails_BindsEachFileOfItsLanguageToNothing_WithWhy_AndIsAskedAgainAtTheNextSync()
    {
        var failing = new Failing();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(failing);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["src/caller.toy is bound by no build: its resolver failed: the toy toolchain is gone"], queries.UnreadOf(queries.Card("toy:Caller")));
        Assert.Equal(0, Made(queries, "toy:Kept"));

        // Its whole language is said lacking, with its files.
        var lacking = Assert.Single(queries.Affecting.Lacking);
        Assert.Equal(new ExtractLack("toy", "its resolver failed: the toy toolchain is gone"), lacking.Lack);
        Assert.Equal(["src/caller.toy", "src/kept.toy"], lacking.Files);

        var asked = failing.Asked;
        await tree.SyncAsync();

        Assert.Equal(asked + 1, failing.Asked);
    }

    /// <summary>
    /// A resolver that lacks what every project of its language needs says so in its own words, never as a failure of its own; and
    /// one that lacks it for one project alone says it of that project's files, each asked of it again at every sync until it binds
    /// them, while its other files are bound.
    /// </summary>
    [Fact]
    public async Task AResolverThatLacksItsTool_SaysSoInItsOwnWords_OfItsLanguage_OrOfOneProjectAlone()
    {
        const string Why = "the toy SDK is not installed here: install it, so that 'toy' is on PATH";
        var lacking = new LackingTool { Whole = Why };
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(lacking);
        tree.Write("a/kept.toy", "class Kept\n");
        tree.Write("b/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        var whole = Assert.Single(queries.Affecting.Lacking);
        Assert.Equal((new ExtractLack("toy", Why), "toy is bound to nothing here: " + Why), (whole.Lack, whole.Lack.Said));
        Assert.Equal([$"b/caller.toy is bound by no build: {Why}"], queries.UnreadOf(queries.Card("toy:Caller")));

        (lacking.Whole, lacking.Below) = (null, "b/");
        await tree.SyncAsync();
        queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        var project = Assert.Single(queries.Affecting.Lacking);
        Assert.Equal((new ExtractLack("toy", LackingTool.Why) { Project = "b/" }, "b/caller.toy"), (project.Lack, Assert.Single(project.Files)));
        Assert.Equal(0, Made(queries, "toy:Kept"));

        // The tool is there now, and nothing of the tree moved.
        lacking.Below = null;
        await tree.SyncAsync();
        queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Empty(queries.Affecting.Lacking);
        Assert.Equal(1, Made(queries, "toy:Kept"));
    }

    /// <summary>
    /// A tool that stays away is asked again at each sync and has nothing linked again: with nine files of its language, a sync by
    /// paths of one file of another, and a whole one, reads that file alone, and the others' extracts are the very ones held. Where
    /// what is lacking moves - the same words, of another project - each is written again.
    /// </summary>
    [Fact]
    public async Task AToolThatStaysAway_HasNothingLinkedAgain_AndWhatIsLackingWrittenWhereItMoves()
    {
        var lacking = new LackingTool { Below = "b/" };
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(lacking);

        foreach (var at in Enumerable.Range(0, 9))
        {
            tree.Write($"b/c/f{at}.toy", $"class F{at}\ncall F0\n");
        }

        tree.Write("docs/a.md", "# A\n");
        await tree.CommitAsync();
        var first = await tree.SyncAsync();
        var before = (await CodebaseGraphToolTests.QueriesAsync(tree)).Files.Where(file => file.Value.Language == "toy").ToDictionary(file => file.Key, file => file.Value.Extract, StringComparer.Ordinal);
        Assert.Equal(9, before.Count);

        tree.Write("docs/a.md", "# B\n");
        var again = await tree.SyncAsync();
        Assert.True(first.Resolved >= 9, $"{first.Resolved} references linked first");
        Assert.True(again.Resolved is null or 0, $"{again.Resolved} references linked again");
        var after = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.All(before, file => Assert.Equal(file.Value, after.Files[file.Key].Extract));

        lacking.Below = "b/c/";
        await tree.SyncAsync();
        after = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.Equal("b/c/", Assert.Single(after.Affecting.Lacking).Lack.Project);
        Assert.All(before, file => Assert.NotEqual(file.Value, after.Files[file.Key].Extract));
    }

    /// <summary>An extract bound to nothing for a lack is that very extract, bound so again: only another lack, or a file read again, makes one.</summary>
    [Fact]
    public void AnExtractBoundToNothingForTheSameLack_IsTheSameOne()
    {
        var lack = new ExtractLack("toy", "it is not here") { Project = "a" };
        var once = CodeGraphResolvers.Lacking(new FileExtract([]), lack);
        var again = CodeGraphResolvers.Lacking(once.Extract, lack with { });

        Assert.Same(once.Extract, again.Extract);
        Assert.Equal(once.Tag, again.Tag);
        Assert.NotSame(once.Extract, CodeGraphResolvers.Lacking(once.Extract, lack with { Project = "b" }).Extract);
        Assert.Equal(4, new[] { lack, lack with { Project = "b" }, lack with { Project = null }, lack with { Language = "other" } }.Select(one => CodeGraphResolvers.Lacking(new FileExtract([]), one).Tag).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>A toy resolver that lacks its tool for every file, or for those below one folder.</summary>
    private sealed class LackingTool : ICodeGraphResolver
    {
        public const string Why = "this project names no toy compiler: add one to it";

        private readonly ToyResolver _toy = new([]);

        /// <summary>Why it binds nothing at all; null where it binds.</summary>
        public string? Whole { get; set; }

        /// <summary>The folder whose files it lacks the tool for; null for none.</summary>
        public string? Below { get; set; }

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
            => Whole is { } why ? throw new CodeGraphLackingException(why) : _toy.JudgeAsync(tree, cancellationToken);

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => (await _toy.BindAsync(request, cancellationToken)).ToDictionary(
                file => file.Key,
                file => Below is { } below && file.Key.StartsWith(below, StringComparison.Ordinal)
                    ? CodeGraphResolvers.Lacking(request.Held(file.Key)!, new ExtractLack(Language, Why) { Project = below })
                    : file.Value,
                StringComparer.Ordinal);
    }

    /// <summary>
    /// A file a failure bound to nothing leaves the set of those told again at each sync by paths once it is bound again: in
    /// trees of 3, 6 and 9 files every one of which a failure bound to nothing, a sync by paths after the one that bound them
    /// again tells its resolver the one file it changed alone - as many files asked whatever the failure left. Red where a file
    /// bound again stays among the failing, told again at every sync by paths.
    /// </summary>
    [Fact]
    public async Task AFileBoundAgainAfterAFailure_IsToldNoMore_AsManyAskedWhateverTheFailureLeft()
    {
        foreach (var size in new[] { 3, 6, 9 })
        {
            var recording = new Recording(new FailingOnce(new ToyResolver([])));
            using var tree = await CodebaseGraphTree.CreateAsync();
            tree.Resolving(recording);

            foreach (var at in Enumerable.Range(0, size))
            {
                tree.Write($"src/f{at}.toy", $"class F{at}\n");
            }

            await tree.CommitAsync();
            await tree.SyncAsync();
            ((FailingOnce)recording.Inner).Armed = true;
            await tree.SyncAsync();
            await tree.SyncPathsAsync("src/f0.toy");
            tree.Write("src/f1.toy", "class F1\nclass More\n");

            await tree.SyncPathsAsync("src/f1.toy");

            Assert.Equal(["src/f1.toy"], recording.Changed[^1]!.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// A view dropped is dropped by each resolver at the view's own place, once, after its records are taken out - none told
    /// before - so what a resolver holds in memory goes with the view. Red where the service drops a view telling no resolver.
    /// </summary>
    [Fact]
    public async Task AViewDropped_IsDroppedByEachResolverAtTheViewsPlace()
    {
        var recording = new Recording(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(recording);
        tree.Write("src/a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        await tree.SyncViewAsync("agent", await tree.WorktreeAsync("agent"));

        // The premise: syncing the base and the view drops nothing.
        Assert.Empty(recording.DroppedPlaces);

        await tree.DropAsync("agent");

        Assert.Equal([Path.Combine(tree.Run.GraphResolvedDirectory("agent"), recording.Language)], recording.DroppedPlaces);
        Assert.False(Directory.Exists(tree.Run.GraphResolvedDirectory("agent")));
    }

    /// <summary>
    /// A compare asks a resolver to bind, of each side, the files that hold another text there than the tree's, once a side: the
    /// side the tree stands as is the tree, bound by its sync, and asked of nothing; a file neither side changed is none of
    /// either; and where the tree moved on since the sides were read, each side is bound once. Red where a side that holds what
    /// the tree does is bound again.
    /// </summary>
    [Fact]
    public async Task ACompare_BindsOfEachSideTheFilesThatHoldAnotherTextThanTheTrees_AndNothingOfTheSideTheTreeStandsAs()
    {
        var recording = new Recording(new ToyResolver([]));
        using var kept = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(recording);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\n");
        tree.Write("src/c.toy", "class C\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A2\n");
        File.Delete(Path.Combine(tree.Tree, "src", "c.toy"));
        tree.Write("src/d.toy", "class D\n");

        // The files as the sides hold them after the change are copies of the tree's now, kept apart from it.
        List<CodeFileSides> sides = [];

        foreach (var name in new[] { "a", "b", "c", "d" })
        {
            var (path, file, copy) = ($"src/{name}.toy", Path.Combine(tree.Tree, "src", $"{name}.toy"), Path.Combine(kept.Path, name));

            if (File.Exists(file))
            {
                File.Copy(file, copy);
            }

            sides.Add(new CodeFileSides(
                path,
                name == "d" ? CodeFileSide.Nothing : new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{path}")).Trim()),
                File.Exists(copy) ? new CodeFileSide.Bytes(copy, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(copy))) : CodeFileSide.Nothing));
        }

        const string Were = "src/a.toy=class A\n|src/c.toy=class C\n|src/d.toy=none";
        Assert.NotNull((await tree.Service.CompareAsync(tree.Request(), sides, reach: true, TestContext.Current.CancellationToken)).Before);
        Assert.Equal([Were], recording.Versions);

        // The tree goes back on one of them: the side after the change is another than the tree, in that file alone.
        recording.Versions.Clear();
        tree.Write("src/a.toy", "class A\n");
        Assert.NotNull((await tree.Service.CompareAsync(tree.Request(), sides, reach: true, TestContext.Current.CancellationToken)).Before);
        Assert.Equal(["src/a.toy=class A2\n", "src/c.toy=class C\n|src/d.toy=none"], recording.Versions);
    }

    /// <summary>
    /// A file the graph keeps out as generated code is held by a side with its text, which its build compiles: a resolver is asked
    /// to bind the side with it, never as if the side held no such file - here where a change left its bytes as they were, and the
    /// tree has since been given others. A side that holds a file that is no text it could read is bound by none, with why.
    /// </summary>
    /// <param name="readable">Whether the file is text; else its bytes are none.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASideOfAGeneratedFileKeptOut_HoldsItsText_AndOneThatWasNotReadIsNeverTakenForNoFile(bool readable)
    {
        const string made = "// generated\nclass A\n";
        var recording = new Recording(new ToyResolver([]));
        using var kept = new TempDirectory();
        using var tree = await CodebaseGraphTree.CreateAsync(CodebaseGraphShape.Default with { ExcludeGenerated = true });
        tree.Resolving(recording);
        tree.Write("src/a.toy", "// generated\nclass Other\n");
        tree.Write("src/b.toy", "class B\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var copy = Path.Combine(kept.Path, "a");
        File.WriteAllBytes(copy, readable ? System.Text.Encoding.UTF8.GetBytes(made) : [0, 1, 2, 0]);
        var side = new CodeFileSide.Bytes(copy, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(copy)));
        var compared = await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/a.toy", side, side)], reach: true, TestContext.Current.CancellationToken);

        if (readable)
        {
            Assert.Null(compared.Unheld);
            Assert.Equal([$"src/a.toy={made}", $"src/a.toy={made}"], recording.Versions);
            return;
        }

        Assert.Null(compared.Unheld);
        var lacking = Assert.Single(compared.Before!.Lacking!);
        Assert.Equal(["src/a.toy"], lacking.Files);
        Assert.StartsWith("toy on a side of the change is bound to nothing here: one of them was not read: 'src/a.toy', ", lacking.Lack.Said, StringComparison.Ordinal);
        Assert.Empty(recording.Versions);
    }

    /// <summary>
    /// A side of a compare whose bind fails is a lack of the projects of its files, saying the resolver's
    /// failure - never told as one whose changed file alone is bound to nothing, where each other file keeps what it is bound to in the
    /// tree. A side's file answered against the contract is bound to nothing, and its change is told as any other.
    /// </summary>
    /// <param name="fails">Whether the bind of a version throws; else it answers a file read with no compiler.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AVersionWhoseBindFails_IsPassedOn_AndAFileOfOneAnsweredAgainstTheContractIsBoundToNothing(bool fails)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new VersionAnswering(new ToyResolver([]), bound => fails
            ? throw new InvalidOperationException("a record of the toy's does not read.")
            : bound.ToDictionary(file => file.Key, file => file.Value with { Bound = false }, StringComparer.Ordinal)));
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A2\n");

        var file = Path.Combine(tree.Tree, "src", "a.toy");
        var compared = await tree.Service.CompareAsync(
            tree.Request(),
            [new CodeFileSides("src/a.toy", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim()), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))))],
            reach: true,
            TestContext.Current.CancellationToken);

        if (fails)
        {
            Assert.Null(compared.Unheld);
            var lacking = Assert.Single(compared.Before!.Lacking!);
            Assert.Equal(["src/a.toy"], lacking.Files);
            Assert.Equal("toy on a side of the change is bound to nothing here: its resolver failed: a record of the toy's does not read", lacking.Lack.Said);
            return;
        }

        Assert.Null(compared.Unheld);
        Assert.Contains(compared.Before!.Changes, was => was.Change.Path == "src/a.toy" && was.Held);
    }

    /// <summary>
    /// Memory that runs out in any ask of a resolver ends the sync with it, no file of the language said to be bound to nothing:
    /// the graph before stands, byte for byte, and the next sync that has the room takes the change. The command ends as the
    /// harness's own failure to work here, with the sync named beside it - where it runs out in one file bound beside others too.
    /// </summary>
    /// <param name="ask">The ask it runs out in.</param>
    [Theory]
    [InlineData(nameof(ICodeGraphResolver.JudgeAsync))]
    [InlineData(nameof(ICodeGraphResolver.GeneratingAsync))]
    [InlineData(nameof(ICodeGraphResolver.BindAsync))]
    [InlineData(nameof(DssHarness.Core.Walks.SideBySide))]
    public async Task MemoryThatRunsOutInAResolver_EndsTheSync_AndTheGraphBeforeStands(string ask)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var telling = new Telling(new ToyResolver([]));
        tree.Resolving(telling);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/other.toy", "class Other\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var before = File.ReadAllBytes(tree.Run.GraphManifestFile);
        tree.Write("src/other.toy", "class Other\ncall Kept\n");

        telling.Short = ask;
        var ended = await Record.ExceptionAsync(() => tree.SyncAsync());

        Assert.NotNull(ended);
        Assert.True(DssHarness.Core.Results.KnownCauses.OutOfMemory(ended));
        Assert.Equal(DssHarness.Core.Results.HarnessExit.FileFailed, DssHarness.Core.Results.KnownCauses.MeaningAmong(ended).ExitCode);
        tree.Output.Received(1).Warn("graph", CodebaseGraphService.MemoryRanOut(tree.Run));
        Assert.Equal(before, File.ReadAllBytes(tree.Run.GraphManifestFile));

        telling.Short = null;
        await tree.SyncAsync();

        Assert.Contains(tree.Symbols().Edges, edge => edge.From == "toy:Other" && edge.To == "toy:Kept");
    }

    /// <summary>A resolver that meets no more memory over a file longer than any object .NET makes failed on that file: its language is bound to nothing with why, and the sync goes on.</summary>
    [Fact]
    public async Task NoMoreMemoryInAResolver_OverAFileLongerThanAnyObject_IsItsFailure()
    {
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["a.toy"] = new(new string('a', 40), CodeFileStates.Parsed, 3_000_000_000) { Language = "toy", Extract = "kept" },
        };
        var tree = new CodeGraphTree(Path.GetTempPath(), Path.GetTempPath(), entries);
        var resolver = new Telling(new ToyResolver([])) { Short = nameof(ICodeGraphResolver.BindAsync) };

        var runner = new HarnessFactory().ProcessRunner;

        var bound = await new CodeGraphResolvers([resolver], runner).BindAsync(resolver, tree, _ => null, new ResolverPreparation(runner), TestContext.Current.CancellationToken);

        Assert.Equal("its resolver failed: of its longest file, it is 3,000,000,000 bytes long, and what was made of it is past the largest object .NET makes", bound.Failed);
    }

    /// <summary>Memory that runs out as a version is bound ends the compare with it: never told as why the view before the changes is not held.</summary>
    [Fact]
    public async Task MemoryThatRunsOutAsAVersionIsBound_EndsTheCompare()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new VersionAnswering(new ToyResolver([]), _ => throw new OutOfMemoryException()));
        tree.Write("src/a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A2\n");
        var file = Path.Combine(tree.Tree, "src", "a.toy");
        var was = new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim());
        var now = new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file)));

        await Assert.ThrowsAsync<OutOfMemoryException>(() => tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/a.toy", was, now)], reach: true, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A defect met while the view before a compare's changes is told - a plain <see cref="InvalidOperationException"/>, as the
    /// harness's own code raises one, here past the version's bind - passes on as one: never told as why the view is not held,
    /// as a version not bound, a file failure and the harness's own failures are. Red where the view's catch takes a plain
    /// invalid operation too (<c>CodebaseGraphService</c>, the view before changes).
    /// </summary>
    [Fact]
    public async Task ADefectWhileTheViewBeforeChangesIsTold_PassesOnAsOne()
    {
        var armed = false;
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new VersionAnswering(new ToyResolver([]), bound =>
        {
            armed = true;
            return bound;
        }));
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A2\n");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        watch.Before = (_, _) =>
        {
            if (armed)
            {
                armed = false;
                throw new InvalidOperationException("a defect of the harness's own");
            }
        };

        var file = Path.Combine(tree.Tree, "src", "a.toy");
        var failed = await Assert.ThrowsAsync<InvalidOperationException>(async () => await tree.Service.CompareAsync(
            tree.Request(),
            [new CodeFileSides("src/a.toy", new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim()), new CodeFileSide.Bytes(file, DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(file))))],
            reach: true,
            TestContext.Current.CancellationToken));

        Assert.Equal("a defect of the harness's own", failed.Message);
    }

    /// <summary>
    /// A version whose resolver fails as it binds, or one of whose files was not read, is not bound, said by a failure of its
    /// own (<see cref="VersionNotBoundException"/>) - the one a view before changes is taken by beside a file failure and the
    /// harness's own failures, so any other failure in it, a defect among them, is never told as one. Red where it is a plain
    /// <see cref="InvalidOperationException"/>, as a defect is.
    /// </summary>
    /// <param name="read">Whether the version's file was read; else its resolver fails.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AVersionNotBound_IsSaidByAFailureOfItsOwn(bool read)
    {
        var entry = new CodeGraphFileEntry(new string('a', 40), CodeFileStates.Parsed, 1) { Language = "toy", Extract = "x" };
        var tree = new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["src/a.toy"] = entry });
        CodeGraphSideText text = read ? new CodeGraphSideText.Whole("class A\n") : new CodeGraphSideText.Unread("its bytes are no text");
        var version = new CodeGraphVersion(tree, tree, new Dictionary<string, CodeGraphSideText>(StringComparer.Ordinal) { ["src/a.toy"] = text }, _ => null);
        var failing = new VersionAnswering(new ToyResolver([]), _ => throw new InvalidOperationException("a record of the toy's does not read."));

        var failed = await Assert.ThrowsAsync<VersionNotBoundException>(() => CodeGraphResolvers.BindVersionAsync(failing, version, TestContext.Current.CancellationToken));

        Assert.StartsWith(read ? "no version of the tree's toy files is bound: its resolver failed: " : "no version of the tree's toy files is bound: one of them was not read: 'src/a.toy', ", failed.Message, StringComparison.Ordinal);
        Assert.Equal(read, failed.InnerException is InvalidOperationException);
    }

    /// <summary>
    /// A view's drop takes out what a resolver keeps of it only while it holds the resolver's place, as a bind of it holds it
    /// (<see cref="DssHarness.Core.Orchestration.OrchestrationStore.HoldGraphResolvedAsync"/>): another process's bind of the
    /// place, under way, is waited for - nothing of the view taken out meanwhile - and the view's places go once it let go.
    /// Red where the drop deletes a place another process's bind of it holds.
    /// </summary>
    [Fact]
    public async Task AViewsDrop_WaitsForAnotherProcesssBindOfItsPlace_TakingNothingOutMeanwhile()
    {
        var recording = new Recording(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(recording);
        tree.Write("src/a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        await tree.SyncViewAsync("agent", await tree.WorktreeAsync("agent"));
        var place = Path.Combine(tree.Run.GraphResolvedDirectory("agent"), recording.Language);
        Directory.CreateDirectory(place);
        var other = await new DssHarness.Core.Orchestration.OrchestrationStore(tree.Harness.FileSystem, Substitute.For<DssHarness.Core.Output.IHarnessOutput>()).HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken);
        var waits = DssHarness.Core.Platform.MachineWideHold.WaitBegins(DssHarness.Core.Orchestration.OrchestrationStore.GraphResolvedLock(place));
        Task dropping;

        try
        {
            dropping = tree.DropAsync("agent");

            // The drop met the other's hold of the place and waits for it, the place still there.
            Assert.Same(waits, await Task.WhenAny(waits, dropping));
            Assert.True(Directory.Exists(place));
        }
        catch
        {
            other.Dispose();
            throw;
        }

        other.Dispose();
        await dropping.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        Assert.Equal([place], recording.DroppedPlaces);
        Assert.False(Directory.Exists(tree.Run.GraphResolvedDirectory("agent")));
    }

    /// <summary>
    /// A view's drop waiting for another process's bind of a resolver's place of it ends with the drop's token: it throws
    /// cancelled, nothing of the view taken out - its place there, the view still named among the graph's, so the drop is
    /// asked again - and holding no place, free for any once the other lets go. Red where the drop's wait for the place is not
    /// ended by its token.
    /// </summary>
    [Fact]
    public async Task AViewsDropWaitingForAnotherProcesssBindOfItsPlace_EndsWithItsToken_TakingNothingOut_AndHoldingNoPlace()
    {
        var recording = new Recording(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(recording);
        tree.Write("src/a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        await tree.SyncViewAsync("agent", await tree.WorktreeAsync("agent"));
        var place = Path.Combine(tree.Run.GraphResolvedDirectory("agent"), recording.Language);
        Directory.CreateDirectory(place);
        var name = DssHarness.Core.Orchestration.OrchestrationStore.GraphResolvedLock(place);
        var other = await new DssHarness.Core.Orchestration.OrchestrationStore(tree.Harness.FileSystem, Substitute.For<DssHarness.Core.Output.IHarnessOutput>()).HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken);
        var waits = DssHarness.Core.Platform.MachineWideHold.WaitBegins(name);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        try
        {
            var dropping = tree.Service.DropViewAsync(tree.Run, "agent", stop.Token);

            // The drop met the other's hold of the place and waits for it; its token then fires.
            Assert.Same(waits, await Task.WhenAny(waits, dropping));
            await stop.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dropping.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken));
            Assert.True(Directory.Exists(place));
            Assert.Contains("agent", tree.Store.GraphViews(tree.Run));
        }
        finally
        {
            other.Dispose();
        }

        using var free = DssHarness.Core.Platform.MachineWideMutex.TryHold(name, $"'{place}'");
        Assert.NotNull(free);
    }

    /// <summary>
    /// A view's drop that failed part way leaves nothing of the view in memory: the sync that follows it hands each resolver no
    /// telling of the generators to follow, as a resolver that dropped the view's place no longer sees what moved since one was
    /// made. Red where the view is let go of only once the whole drop is done.
    /// </summary>
    [Fact]
    public async Task AViewWhoseDropFailed_IsToldItsGeneratorsByNoTellingMadeBefore()
    {
        var recording = new Recording(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(recording);
        tree.Write("src/a.toy", "class A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var worktree = await tree.WorktreeAsync("agent");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.WithFiles(files);
        await tree.SyncViewAsync("agent", worktree);
        var resolved = tree.Run.GraphResolvedDirectory("agent");
        Directory.CreateDirectory(Path.Combine(resolved, "toy"));
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.DeleteDirectory) && arguments?[0] as string == resolved)
            {
                throw new IOException("a file there is held");
            }
        };

        // The premise: a sync of the view by a path follows the telling of its last.
        File.WriteAllText(Path.Combine(worktree, "src", "a.toy"), "class A\nclass More\n");
        await tree.Service.SyncPathsAsync(tree.Request("agent", worktree), ["src/a.toy"], TestContext.Current.CancellationToken);
        Assert.NotNull(recording.Told[^1]);

        await Assert.ThrowsAsync<IOException>(() => tree.DropAsync("agent"));
        File.WriteAllText(Path.Combine(worktree, "src", "a.toy"), "class A\nclass Other\n");
        await tree.Service.SyncPathsAsync(tree.Request("agent", worktree), ["src/a.toy"], TestContext.Current.CancellationToken);

        Assert.Null(recording.Told[^1]);
    }

    /// <summary>
    /// Each whole fallback a resolver makes though a sync by paths told it its change - its judgement
    /// (<see cref="CodeGraphJudgement.Whole"/>) and its bind, by the first why it tells
    /// (<see cref="CodeGraphResolveRequest.BoundWhole"/>) - is said once in the sync's text
    /// (<see cref="CodebaseGraphService.ResolvedWhole"/>) and kept among its notes (<see cref="CodebaseGraphSynced.Notes"/>),
    /// in that order; a first sync, told no change, says none. Red where any is made in silence, said twice, said by a later
    /// why the bind told, or said of a sync told no change.
    /// </summary>
    [Fact]
    public async Task EachWholeFallbackOfASyncToldItsChange_IsSaidOnceWithWhy_AndKeptAmongItsNotes()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new SayingWhole(new ToyResolver([])));
        tree.Write("src/kept.toy", "class Kept\n");
        await tree.CommitAsync();
        var first = await tree.SyncAsync();
        tree.Write("src/kept.toy", "class Kept\nclass More\n");

        var byPaths = await tree.SyncPathsAsync("src/kept.toy");

        string[] said =
        [
            CodebaseGraphService.ResolvedWhole(tree.Run, CodebaseGraphService.BaseView, "toy", CodebaseGraphService.WholeJudged, SayingWhole.Judged),
            CodebaseGraphService.ResolvedWhole(tree.Run, CodebaseGraphService.BaseView, "toy", CodebaseGraphService.WholeBound, SayingWhole.Bound),
        ];
        Assert.Empty(first.Notes);
        Assert.Equal(said, byPaths!.Notes);
        Assert.Equal(
            $"the codebase graph's view '{CodebaseGraphService.BaseView}' of run '{tree.Run.Name}': its toy resolver bound the tree whole, though the sync told it its change - {SayingWhole.Bound}.",
            said[1]);

        foreach (var note in said)
        {
            tree.Output.Received(1).Info("graph", note);
        }
    }

    /// <summary>
    /// A resolver that failed a sync by paths has what its projects' builds read outside the tree read again by no record, so
    /// the generators of its tree's projects are told whole - said with why (<see cref="CodebaseGraphService.WholeToldFailed"/>),
    /// once, among the sync's notes. Red where that telling is made in silence.
    /// </summary>
    [Fact]
    public async Task AResolverThatFailedASyncByPaths_HasItsGeneratorsToldWhole_SayingWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Failing());
        tree.Write("src/kept.toy", "class Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/kept.toy", "class Kept\nclass More\n");

        var byPaths = await tree.SyncPathsAsync("src/kept.toy");

        var said = CodebaseGraphService.ResolvedWhole(tree.Run, CodebaseGraphService.BaseView, "toy", CodebaseGraphService.WholeTold, CodebaseGraphService.WholeToldFailed);
        var failed = CodebaseGraphService.ResolvedAnew(tree.Run, CodebaseGraphService.BaseView, "every toy file is bound to nothing until the next sync asks again: its resolver failed: the toy toolchain is gone");
        Assert.Equal([failed, said], byPaths!.Notes);
        tree.Output.Received(1).Info("graph", said);
    }

    /// <summary>
    /// A resolver that cannot follow the telling a sync hands it tells every project's generators, and the sync says so once, in
    /// the resolver's own words (<see cref="CodeGraphGenerating.ToldWhole"/>), in its text and among its notes; one it
    /// follows says none.
    /// </summary>
    [Fact]
    public async Task AResolverThatCannotFollowItsTelling_HasTheSyncSayWhy_InItsOwnWords()
    {
        const string Why = "its last telling of them was another's";
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A\nclass More\n");

        var followed = await tree.SyncPathsAsync("src/a.toy");
        telling.Unfollowed = Why;
        tree.Write("src/a.toy", "class A\n");
        var whole = await tree.SyncPathsAsync("src/a.toy");

        var said = CodebaseGraphService.ResolvedWhole(tree.Run, CodebaseGraphService.BaseView, "toy", CodebaseGraphService.WholeTold, Why);
        Assert.Empty(followed!.Notes);
        Assert.Equal([said], whole!.Notes);
        tree.Output.Received(1).Info("graph", said);
    }

    /// <summary>
    /// A resolver that fails as it tells the generators of the tree's projects fails no sync: each project is given what could
    /// not be told with why, said in a warning once; the link result is not written as the manifest's, and the next sync - by
    /// paths, whole, or of a process begun again - links the tree again though nothing of it changed, handing the resolver no
    /// telling to follow, which a sync told its change says with why; the one after it follows a telling again. Red where the
    /// failure is raised, where it is taken for a project that runs none, or where the link it gave is kept.
    /// </summary>
    [Theory]
    [InlineData("by paths")]
    [InlineData("whole")]
    [InlineData("begun again")]
    public async Task AResolverThatFailsTellingTheGenerators_FailsNoSync_AndTellsEveryProjectAtTheNext(string next)
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Write("src/a.toy", "class A\nclass More\n");
        telling.Failure = new InvalidOperationException("its record is held.");

        var failed = await tree.SyncPathsAsync("src/a.toy");
        telling.Failure = null;

        var warned = "the codebase graph's view 'base' of run '" + tree.Run.Name + "': the generators its toy projects run could not be told: its resolver failed: its record is held. Each of those projects is taken to run one no table names, so what one may write is named by nothing, until a link of the tree tells them.";
        Assert.Empty(failed!.Notes);
        tree.Output.Received(1).Warn("graph", warned);
        Assert.Equal(2, telling.Asked.Count);

        var again = next switch
        {
            "by paths" => (await tree.SyncPathsAsync("src/a.toy"))!,
            "whole" => await tree.SyncAsync(),
            _ => await tree.Restarted().SyncAsync(),
        };

        // Every project told by no telling before it, its file with nothing of what the failure said: no lookups were kept of that link.
        var asked = telling.Asked[2..];
        var (told, generators) = Assert.Single(asked);
        Assert.Null(told);
        Assert.Null(generators);
        Assert.Equal(
            next == "by paths" ? [CodebaseGraphService.ResolvedWhole(tree.Run, CodebaseGraphService.BaseView, "toy", CodebaseGraphService.WholeTold, "its last telling of them failed, so there is none to follow")] : [],
            again.Notes);
        tree.Output.Received(1).Warn("graph", warned);

        // Told, the link stands: nothing changed links nothing, and a change follows it.
        await tree.SyncAsync();
        Assert.Equal(3, telling.Asked.Count);
        tree.Write("src/a.toy", "class A\n");
        await tree.SyncPathsAsync("src/a.toy");
        Assert.Equal(4, telling.Asked.Count);
        Assert.NotNull(telling.Asked[3].Told);
        Assert.Null(telling.Asked[3].Generators);
    }

    /// <summary>
    /// A link whose telling failed leaves no link result on disk, though one of the very same files stood there before it: the
    /// tree linked again though no file of it changed, and the tree edited and put back by a process that held nothing of it.
    /// A process that reads the graph then links the tree itself, and the next sync links it and writes its result. Red where
    /// the result linked before is left to stand for the manifest.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATellingThatFails_LeavesNoLinkResultOfTheFilesLinkedBefore(bool edited)
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var (digest, linked) = (tree.Manifest().Digest, Keys(tree.Symbols()));

        telling.Moved = !edited;
        telling.Failure = new InvalidOperationException("its record is held.");

        if (edited)
        {
            // The result left by a sync of those files would stand for them again once they are back.
            tree.Write("src/a.toy", "class A\nclass More\n");
            await tree.SyncPathsAsync("src/a.toy");
            Assert.NotEqual(digest, tree.Manifest().Digest);
            Assert.False(File.Exists(tree.LookupsFile));
            tree.Write("src/a.toy", "class A\n");
            tree.Restarted();
        }

        await tree.SyncAsync();

        Assert.Equal(digest, tree.Manifest().Digest);
        Assert.False(File.Exists(tree.LookupsFile));

        // Nothing moved since: what the failure left alone has the tree linked by each process that asks for it.
        telling.Moved = false;
        telling.Failure = null;
        var asked = telling.Asked.Count;
        Assert.NotNull((await tree.Restarted().ReadOnlyAsync())!.Symbols);
        Assert.Equal(asked + 1, telling.Asked.Count);
        Assert.False(File.Exists(tree.LookupsFile));
        await tree.Restarted().SyncAsync();
        Assert.Equal(asked + 2, telling.Asked.Count);
        Assert.Equal((digest, linked), (tree.Manifest().Digest, Keys(tree.Symbols())));
    }

    /// <summary>
    /// A comparison of a tree whose telling failed, through the service, its resolver failing still: the sync it begins with
    /// links the tree again and tells every project, asking once and warning once; the tree with each side of the change in
    /// it asks nothing more and warns nothing more, its projects said untold as the tree's are. Red where a side is told
    /// whole as a sync whose last telling failed is, or where a side whose tree's telling failed warns again.
    /// </summary>
    [Fact]
    public async Task AComparisonOfATreeWhoseTellingFailed_AsksOnce_AndWarnsOnce()
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim();
        tree.Write("src/a.toy", "class A\nclass More\n");
        telling.Failure = new InvalidOperationException("its record is held.");
        await tree.SyncPathsAsync("src/a.toy");
        var warned = "the codebase graph's view 'base' of run '" + tree.Run.Name + "': the generators its toy projects run could not be told: its resolver failed: its record is held. Each of those projects is taken to run one no table names, so what one may write is named by nothing, until a link of the tree tells them.";
        tree.Output.Received(1).Warn("graph", warned);
        var asked = telling.Asked.Count;

        await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides("src/a.toy", new CodeFileSide.Blob(blob), CodeFileSide.Nothing)], reach: true, TestContext.Current.CancellationToken);

        Assert.Equal(asked + 1, telling.Asked.Count);
        Assert.Null(telling.Asked[^1].Told);
        tree.Output.Received(2).Warn("graph", warned);
    }

    /// <summary>
    /// A comparison of a tree whose lookups stand, by a process that holds nothing of it, links its two sides from those, and a
    /// telling of theirs that fails is of them alone: the lookups stay on disk as they were, and the next sync by paths follows
    /// them, told by no telling before it, to the graph a whole link of the files gives. Red where what failed of a side is
    /// written of the tree.
    /// </summary>
    [Fact]
    public async Task AComparisonWhoseTellingFails_LeavesTheTreesLookupsAsTheyWere_AndTheNextSyncByPathsFollowsThem()
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\ncall A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        telling.Failure = new InvalidOperationException("its record is held.");
        var blob = (await tree.RunGitAsync("rev-parse", "HEAD:src/a.toy")).Trim();
        var lookups = File.ReadAllBytes(tree.LookupsFile);

        var compared = await tree.Restarted().Service.CompareAsync(tree.Request(), [new CodeFileSides("src/a.toy", new CodeFileSide.Blob(blob), CodeFileSide.Nothing)], reach: true, TestContext.Current.CancellationToken);

        Assert.Null(compared.Unheld);
        Assert.Equal(lookups, File.ReadAllBytes(tree.LookupsFile));
        telling.Failure = null;
        tree.Write("src/a.toy", "class A\nclass More\n");
        await tree.SyncPathsAsync("src/a.toy");
        Assert.Null(telling.Asked[^1].Told);

        using var whole = await CodebaseGraphTree.CreateAsync();
        whole.Resolving(new TellingGenerators(new ToyResolver([])));
        whole.Write("src/a.toy", "class A\nclass More\n");
        whole.Write("src/b.toy", "class B\ncall A\n");
        whole.Write("build/one.proj", "one\n");
        await whole.CommitAsync();
        await whole.SyncAsync();
        Assert.Equal(Keys(whole.Symbols()), Keys(tree.Symbols()));
    }

    /// <summary>
    /// A process that stops while it links again a tree none of whose files changed - its resolvers' records written, its link
    /// result not - leaves no link result: the one linked from the records before is out before the resolvers bind. The next
    /// process, whose resolver finds its records as they stand and nothing moved, links the tree. A rebuild, which keeps
    /// nothing the run read, is such a link too: the manifest on disk is the one it links again. Red where the result goes
    /// out after the bind, or not at all, or where a rebuild leaves it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProcessStoppedBetweenItsResolversRecordsAndItsLinkResult_LeavesNoResultLinkedBefore(bool rebuild)
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var linked = Keys(tree.Symbols());
        telling.Moved = true;
        bool? stood = null;
        var lookups = tree.LookupsFile;
        telling.Binding = () => stood = File.Exists(lookups);
        telling.Failure = new OperationCanceledException("the sync was stopped.", new CancellationToken(canceled: true));

        await Assert.ThrowsAsync<OperationCanceledException>(() => tree.SyncAsync(rebuild));

        Assert.False(stood);
        Assert.False(File.Exists(tree.LookupsFile));
        (telling.Moved, telling.Binding, telling.Failure) = (false, null, null);
        var asked = telling.Asked.Count;
        await tree.Restarted().SyncAsync();
        Assert.Equal(asked + 1, telling.Asked.Count);
        Assert.Equal(linked, Keys(tree.Symbols()));
    }

    /// <summary>
    /// A sync of a change whose resolver's records were written - what its toolchain read outside the tree moved since the link
    /// - stops before the graph's manifest names the change; the change is then put back exactly, so the manifest and its link
    /// result are of the very files again. The next sync, of the process that stopped and of one begun again, is told by its
    /// resolver that what it judged by was kept of another tree (<see cref="CodeGraphJudgement.KeptOfAnother"/>) though no
    /// project of it is read again, and links the tree as a whole sync of it does, never standing on the link made before the
    /// outside moved. Red where a judgement of records kept of another tree is taken as nothing moved.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecordsAStoppedSyncWroteOfAChangePutBack_AreNeverTakenForTheTreesOwn_ItsLinkMadeAgain(bool restarted)
    {
        var keeping = new KeepingRecords(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(keeping);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("src/b.toy", "class B\ncall A\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var before = Keys(tree.Symbols());
        (keeping.Outside, keeping.Stop) = ("moved", new OperationCanceledException("the sync was stopped.", new CancellationToken(canceled: true)));
        tree.Write("src/a.toy", "class A\nclass More\n");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tree.SyncAsync());

        tree.Write("src/a.toy", "class A\n");

        if (restarted)
        {
            tree.Restarted();
        }

        await tree.SyncAsync();

        using var whole = await CodebaseGraphTree.CreateAsync();
        whole.Resolving(new KeepingRecords(new ToyResolver([])) { Outside = "moved" });
        whole.Write("src/a.toy", "class A\n");
        whole.Write("src/b.toy", "class B\ncall A\n");
        await whole.CommitAsync();
        await whole.SyncAsync();

        // The premise: what the outside gives moved what the link holds.
        Assert.NotEqual(before, Keys(whole.Symbols()));
        Assert.Equal(Keys(whole.Symbols()), Keys(tree.Symbols()));
    }

    /// <summary>
    /// A process whose telling of a tree failed links it again at its next sync though nothing changed and another process's
    /// sync wrote the link result of the very files since: what this one holds is the link given what could not be told. Told
    /// then by no telling before it, it stands: the sync after it asks nothing. Red where the result on disk is taken for the
    /// link this process holds.
    /// </summary>
    [Fact]
    public async Task ATreeWhoseTellingFailed_IsLinkedAgain_ThoughAnotherProcessWroteItsLinkResultSince()
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(telling);
        tree.Write("src/a.toy", "class A\n");
        tree.Write("build/one.proj", "one\n");
        await tree.CommitAsync();
        telling.Failure = new InvalidOperationException("its record is held.");
        await tree.SyncAsync();
        var held = tree.Service;
        telling.Failure = null;
        await tree.Restarted().SyncAsync();
        Assert.True(File.Exists(tree.LookupsFile));
        var asked = telling.Asked.Count;

        await held.SyncAsync(tree.Request(), TestContext.Current.CancellationToken);

        Assert.Equal(asked + 1, telling.Asked.Count);
        Assert.Null(telling.Asked[^1].Told);
        Assert.True(File.Exists(tree.LookupsFile));
        await held.SyncAsync(tree.Request(), TestContext.Current.CancellationToken);
        Assert.Equal(asked + 1, telling.Asked.Count);
    }

    /// <summary>What a link result holds: each node, and each edge by its ends and kind, in its one order.</summary>
    private static string Keys(CodeGraphSymbolsFile symbols)
        => string.Join('\n', symbols.Nodes.Select(node => $"{node.Id} {node.Kind} {string.Join(' ', node.Paths)}").Concat(symbols.Edges.Select(edge => $"{edge.From} {edge.Kind} {edge.To}")));

    /// <summary>
    /// What a resolver's failure as it tells the generators gives, at the one place it is held: each project of its language
    /// what it said, no other file, and the failure beside them; a comparison of a tree whose own telling failed asks the
    /// resolver nothing, and says untold each project among what changed alone; and a stop, and a place it could not see past,
    /// pass; the system's abort of a call of its own is a failure as any other. What failed is said alone, never that nothing
    /// was changed, for the sync goes on. Red where either is taken as a failure, or the abort as a stop, where a comparison
    /// gives every project of the tree, or where a refusal's whole message is said.
    /// </summary>
    [Fact]
    public async Task AFailureOfATelling_IsGivenEachProject_AndAStopPasses()
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        var files = new[] { "a.proj", "b.proj", "c.toy" }.ToDictionary(path => path, path => new CodeGraphFile(path, null, null), StringComparer.Ordinal);
        var tree = new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal));
        Task<CodeGraphGenerated> Told(CodeGraphGenerated? last = null, bool comparing = false) => CodeGraphResolvers.GeneratingAsync(telling, new CodeGraphGenerating(tree, files, last, ["b.proj", "c.toy", "gone.proj"]) { Comparing = comparing }, TestContext.Current.CancellationToken);
        static string[] Given(CodeGraphGenerated told) => [.. told.Given.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key}: {string.Join("; ", file.Value.Generators!)}")];

        telling.Failure = new HarnessException(HarnessExit.CommandFailed, "it broke. Nothing was changed.") { Cause = "it broke." };
        var failed = await Told();
        Assert.Equal("its resolver failed: it broke", failed.Failed);
        Assert.Equal(["a.proj: its resolver failed: it broke", "b.proj: its resolver failed: it broke"], Given(failed));
        Assert.Single(telling.Asked);

        var compared = await Told(failed, comparing: true);
        Assert.Equal("its resolver failed: it broke", compared.Failed);
        Assert.Equal(["b.proj: its resolver failed: it broke"], Given(compared));
        Assert.Single(telling.Asked);

        telling.Failure = new OperationCanceledException("the system ended the read.");
        Assert.Equal("its resolver failed: the system ended the read", (await Told()).Failed);
        telling.Failure = new OperationCanceledException(new CancellationToken(canceled: true));
        Assert.Same(telling.Failure, await Assert.ThrowsAsync<OperationCanceledException>(() => Told()));
        telling.Failure = new UntoldPathException("a.proj", "src", UntoldPast.Why);
        Assert.Same(telling.Failure, await Assert.ThrowsAsync<UntoldPathException>(() => Told()));
        telling.Failure = null;
        Assert.Null((await Told()).Failed);
    }

    /// <summary>
    /// A resolver is asked of a tree that holds a file it reads - of its language, kept out of the graph or not, of another its
    /// toolchain reads, or a project of it by its name's ending, in any case - or whose change does, where the ask is told
    /// one, and of no other: its judgement, its bind, its telling of the generators and its units alike. Red where a tree of
    /// projects alone, or a change bringing its first file, asks nothing, and where a tree of another language asks.
    /// </summary>
    [Theory]
    [InlineData("a.toy", "toy", false, true)]
    [InlineData("a.toy", "toy", true, true)]
    [InlineData("a.page", "page", false, true)]
    [InlineData("a/One.PROJ", "xml", false, true)]
    [InlineData("a.md", "markdown", false, false)]
    public async Task AResolver_IsAskedOfATreeThatHoldsAFileItReads_OrWhoseChangeDoes_AndOfNoOther(string path, string language, bool generated, bool asked)
    {
        var stop = TestContext.Current.CancellationToken;
        var files = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal) { [path] = new(path, language, new FileExtract([])) };
        var holding = Tree(new CodeGraphFileEntry(new string('a', 40), generated ? CodeFileStates.Generated : CodeFileStates.Parsed, 1) { Language = language, Extract = "x" });
        var bare = Tree(null);
        IReadOnlyList<string> all = ["judge", "bind", "generating", "units"];

        Assert.Equal(asked ? all : [], await AskedAsync(holding, []));
        Assert.Equal(asked ? ["generating", "units"] : Array.Empty<string>(), await AskedAsync(bare, [path]));
        Assert.Empty(await AskedAsync(bare, []));

        CodeGraphTree Tree(CodeGraphFileEntry? entry)
        {
            var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);

            if (entry is not null)
            {
                entries[path] = entry;
            }

            return new("root", "place", entries) { LinkedFiles = CodeGraphLinkedFiles.Of(entries) };
        }

        async Task<IReadOnlyList<string>> AskedAsync(CodeGraphTree tree, IReadOnlyCollection<string> changed)
        {
            var resolver = new Asked();
            var resolvers = new CodeGraphResolvers([resolver], Substitute.For<DssHarness.Core.Processes.IProcessRunner>());
            _ = await CodeGraphResolvers.MovedAsync(resolver, tree, resolvers.Preparation(), stop);
            var judged = resolver.Of.Count;
            _ = await resolvers.BindAsync(resolver, tree, _ => null, resolvers.Preparation(), stop);

            // A bind judges the tree itself where no judgement of it was kept.
            resolver.Of.RemoveRange(judged, resolver.Of.Count(of => of == "judge") - judged);
            _ = await CodeGraphResolvers.GeneratingAsync(resolver, new CodeGraphGenerating(tree, files, null, changed), stop);
            _ = await CodeGraphResolvers.UnitsOfAsync(resolver, tree, _ => null, changed.ToHashSet(StringComparer.Ordinal), _ => [language], stop);
            return resolver.Of;
        }
    }

    /// <summary>
    /// The counts a tree's maker keeps beside its entries (<see cref="CodeGraphLinkedFiles.Languages"/>,
    /// <see cref="CodeGraphLinkedFiles.Endings"/>) are, changed by a change alone, those of the entries it leaves: a language or
    /// an ending the last file of which went is none of the tree's.
    /// </summary>
    [Fact]
    public void WhatATreeHoldsOfEachLanguageAndEnding_ChangedByAChange_IsThatOfItsEntries()
    {
        var toy = new CodeGraphFileEntry(new string('a', 40), CodeFileStates.Parsed, 1) { Language = "toy", Extract = "x" };
        var unread = new CodeGraphFileEntry(new string('b', 40), CodeFileStates.Listed, 1);
        var kept = CodeGraphLinkedFiles.None.With([("a.toy", null, toy), ("b.toy", null, toy), ("c.PROJ", null, unread), ("LICENSE", null, unread)]);

        Assert.Equal("toy 2", Said(kept.Languages));
        Assert.Equal(".PROJ 1, .toy 2", Said(kept.Endings));

        var left = kept.With([("a.toy", toy, null), ("b.toy", toy, unread), ("c.PROJ", unread, null)]);

        Assert.Empty(left.Languages);
        Assert.Equal(".toy 1", Said(left.Endings));

        static string Said(IEnumerable<KeyValuePair<string, int>> counts) => string.Join(", ", counts.Select(count => $"{count.Key} {count.Value}"));
    }

    /// <summary>
    /// What a tree the resolver was not asked of answered is handed back to it as no telling, for it is none of its own: the
    /// first telling of a tree that comes to hold a project of it tells every project. Red where the resolver is handed it.
    /// </summary>
    [Fact]
    public async Task TheFirstTellingOfATreeThatComesToHoldAProject_FollowsNone()
    {
        var telling = new TellingGenerators(new ToyResolver([]));
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal);
        var files = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal);
        Task<CodeGraphGenerated> Told(CodeGraphGenerated? last, params string[] changed)
            => CodeGraphResolvers.GeneratingAsync(telling, new CodeGraphGenerating(new CodeGraphTree("root", "place", entries), files, last, changed), TestContext.Current.CancellationToken);
        var none = await Told(null);

        Assert.Same(CodeGraphGenerated.NotAsked, none);
        Assert.Empty(telling.Asked);

        entries["a.proj"] = new(new string('a', 40), CodeFileStates.Parsed, 1) { Language = "xml", Extract = "x" };
        files["a.proj"] = new("a.proj", "xml", new FileExtract([]));
        var told = await Told(none, "a.proj");
        _ = await Told(told, "a.proj");

        Assert.Equal([null, told], telling.Asked.Select(ask => ask.Told));
    }

    /// <summary>
    /// A resolver whose builds run no generator answers so of a tree it was asked of, and that answer is a telling as any: the
    /// next is handed it, with what changed since alone. Red where it is taken for what stands for a tree it was not asked of,
    /// which no telling follows, so every project is told again at every sync by paths.
    /// </summary>
    [Fact]
    public async Task TheAnswerOfAResolverThatRunsNoGenerator_IsATellingTheNextFollows()
    {
        var telling = new TellsNone(new ToyResolver([]));
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["a.proj"] = new(new string('a', 40), CodeFileStates.Parsed, 1) { Language = "xml", Extract = "x" } };
        var files = new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal) { ["a.proj"] = new("a.proj", "xml", new FileExtract([])) };
        Task<CodeGraphGenerated> Told(CodeGraphGenerated? last, params string[] changed)
            => CodeGraphResolvers.GeneratingAsync(telling, new CodeGraphGenerating(new CodeGraphTree("root", "place", entries), files, last, changed), TestContext.Current.CancellationToken);

        var none = await Told(null);
        _ = await Told(none, "a.proj");

        Assert.Same(CodeGraphGenerated.None, none);
        Assert.Equal([null, none], telling.Asked.Select(ask => ask.Told));
        Assert.Equal(["a.proj"], telling.Asked[^1].Changed);
    }

    /// <summary>
    /// The projects of C# a telling's failure says untold are those its telling tells: a project file that reads as one, and no
    /// file projects import, no project of another language, and no C# file.
    /// </summary>
    [Fact]
    public void TheProjectsOfCSharp_AreTheProjectFilesThatReadAsOne()
    {
        var harness = new HarnessFactory();
        var resolver = new CSharpResolver(harness.ProcessRunner, harness.FileSystem, harness.OrchestrationStore, TestHost.System, []);
        (string Path, string Text)[] files =
        [
            ("app/App.csproj", """<Project Sdk="Microsoft.NET.Sdk" />"""),
            ("app/App.fsproj", """<Project Sdk="Microsoft.NET.Sdk" />"""),
            ("Directory.Build.props", "<Project />"),
            ("app/App.cs", "class App;"),
        ];

        Assert.Equal(["app/App.csproj"], files.Where(file => resolver.IsProjectFile(NpmExtractorTests.Extracted(file.Path, file.Text))).Select(file => file.Path));
        Assert.False(resolver.IsProjectFile(new CodeGraphFile("app/Unread.csproj", null, null)));
    }

    /// <summary>
    /// A file a resolver's failure bound to nothing is of the change the next sync by paths tells its resolver
    /// (<see cref="CodeGraphTree.Failing(string)"/>): a judgement that throws once, in a sync that changed nothing, binds every file
    /// of its language to nothing; the next sync by paths - of another file written anew, or of one that reads as it was -
    /// binds each again by a resolver that binds by the change alone, as a whole sync of the tree binds it. Red where the
    /// change told is the paths the sync wrote alone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileAFailureBoundToNothing_IsBoundAgainByTheNextSyncByPaths_AsAWholeSyncBindsIt(bool changing)
    {
        string[] files = ["src/caller.toy", "src/kept.toy", "src/other.toy"];
        var failing = new FailingOnce(new ToyResolver([]));
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(failing);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        tree.Write("src/other.toy", "class Other\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        failing.Armed = true;
        await tree.SyncAsync();
        var failed = (await tree.ReadOnlyAsync())!;

        Assert.False(failing.Armed);
        Assert.All(files, path => Assert.StartsWith(CodeGraphResolvers.Failed, failed.Files[path].Settings, StringComparison.Ordinal));

        var other = changing ? "class Other\ncall Kept\n" : "class Other\n";

        if (changing)
        {
            tree.Write("src/other.toy", other);
        }

        await tree.SyncPathsAsync("src/other.toy");
        var bound = (await tree.ReadOnlyAsync())!;
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        using var whole = await CodebaseGraphTree.CreateAsync();
        whole.Resolving(new ToyResolver([]));
        whole.Write("src/kept.toy", "class Kept\n");
        whole.Write("src/caller.toy", "class Caller\ncall Kept\n");
        whole.Write("src/other.toy", other);
        await whole.CommitAsync();
        await whole.SyncAsync();
        var wholly = (await whole.ReadOnlyAsync())!;

        Assert.All(files, path => Assert.StartsWith(ToyResolver.Tag, bound.Files[path].Settings, StringComparison.Ordinal));
        Assert.Equal(files.Select(path => wholly.Files[path].Settings), files.Select(path => bound.Files[path].Settings));
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Caller")));
        Assert.Equal(changing ? 2 : 1, Made(queries, "toy:Kept"));
    }

    /// <summary>
    /// A resolver that fails stops no other language's binding: a file of a language it does not read keeps what its own
    /// reading and the link give it - its calls linked - never bound to nothing with the failure's why, nor tagged to be bound
    /// again.
    /// </summary>
    [Fact]
    public async Task AResolverThatFails_LeavesEveryOtherLanguagesFiles_AsTheirReadingAndTheLinkGiveThem()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over(tree.Toy, new PythonExtractor(), new ListedExtractor(), new MarkdownExtractor());
        tree.Resolving(new Failing());
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        tree.Write("shop/total.py", "def weigh():\n    return 1\n\n\ndef tally():\n    return weigh()\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var weigh = Assert.IsType<GraphResolve.Found>(queries.Resolve("weigh")).Card;
        var tally = Assert.IsType<GraphResolve.Found>(queries.Resolve("tally")).Card;

        Assert.Equal(["src/caller.toy is bound by no build: its resolver failed: the toy toolchain is gone"], queries.UnreadOf(queries.Card("toy:Caller")));
        Assert.Equal((0, 0), (queries.UnreadOf(weigh).Count, queries.UnreadOf(tally).Count));
        Assert.Equal((1, 1), (weigh.Callers, tally.Callees));
        Assert.False((await tree.ReadOnlyAsync())!.Files["shop/total.py"].Settings?.StartsWith(CodeGraphResolvers.Failed, StringComparison.Ordinal) == true);
    }

    /// <summary>A tree of the toy language and of a second one written as it is, which one resolver (<paramref name="made"/> of it) binds together.</summary>
    private static async Task<CodebaseGraphTree> TwinsAsync(Func<ICodeGraphResolver, ICodeGraphResolver> made)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over(tree.Toy, new ToyExtractor("twin"), new ListedExtractor(), new MarkdownExtractor());
        tree.Resolving(made(new ToyResolver([], also: "twin")));
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        tree.Write("src/kept.twin", "class Kept\ncall Caller\n");
        await tree.CommitAsync();
        return tree;
    }

    /// <summary>
    /// One resolver binds the files of several languages together (<see cref="ICodeGraphResolver.Languages"/>): a reference of
    /// either's to what the other declares is linked, each file's extract stands under its own language's name and version, the
    /// tree is judged once and its records kept in one place, and a change of a file of the one binds again what of the other
    /// named what it declared. Red where the files bound are those of the resolver's own language alone.
    /// </summary>
    [Fact]
    public async Task AResolverOfTwoLanguages_BindsTheFilesOfBothTogether_EachUnderItsOwnLanguage()
    {
        Recording recording = null!;
        using var tree = await TwinsAsync(inner => recording = new Recording(inner));
        await tree.SyncAsync();
        var read = (await tree.ReadOnlyAsync())!;
        var edges = tree.Symbols().Edges;

        Assert.Contains(edges, edge => edge.From == "toy:Caller" && edge.To == "twin:Kept");
        Assert.Contains(edges, edge => edge.From == "twin:Kept" && edge.To == "toy:Caller");
        Assert.Equal(("toy", "twin"), (read.Files["src/caller.toy"].Language, read.Files["src/kept.twin"].Language));
        Assert.All(read.Files.Where(file => file.Key.StartsWith("src/", StringComparison.Ordinal)), file =>
            Assert.Equal(CodeGraphIds.ExtractName(file.Value.Blob!, file.Key, file.Value.Language!, 1, file.Value.Settings), file.Value.Extract));

        tree.Write("src/kept.twin", "class Other\n");
        await tree.SyncPathsAsync("src/kept.twin");

        Assert.DoesNotContain(tree.Symbols().Edges, edge => edge.From == "toy:Caller" && edge.To == "twin:Kept");
    }

    /// <summary>
    /// A resolver of several languages that fails leaves the files of each bound to nothing with what it said, and the next sync
    /// by paths, though of no file of them, binds each again. Red where a failure is of the resolver's own language alone.
    /// </summary>
    [Fact]
    public async Task AFailureOfAResolverOfTwoLanguages_BindsTheFilesOfBothToNothing_AndTheNextSyncBindsThemAgain()
    {
        FailingOnce failing = null!;
        using var tree = await TwinsAsync(inner => failing = new FailingOnce(inner));
        await tree.SyncAsync();
        failing.Armed = true;
        await tree.SyncAsync();
        var failed = (await tree.ReadOnlyAsync())!;

        Assert.All(["src/caller.toy", "src/kept.twin"], path => Assert.StartsWith(CodeGraphResolvers.Failed, failed.Files[path].Settings, StringComparison.Ordinal));

        await tree.SyncPathsAsync("src/none.toy");
        var bound = (await tree.ReadOnlyAsync())!;

        Assert.All(["src/caller.toy", "src/kept.twin"], path => Assert.StartsWith(ToyResolver.Tag, bound.Files[path].Settings, StringComparison.Ordinal));
    }

    /// <summary>A version that is not bound names every language its resolver binds, whose files' views are none.</summary>
    [Fact]
    public async Task AVersionNotBound_NamesEachLanguageItsResolverBinds()
    {
        var entry = new CodeGraphFileEntry(new string('a', 40), CodeFileStates.Parsed, 1) { Language = "twin", Extract = "x" };
        var tree = new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["a.twin"] = entry });
        var version = new CodeGraphVersion(tree, tree, new Dictionary<string, CodeGraphSideText>(StringComparer.Ordinal) { ["a.twin"] = new CodeGraphSideText.Unread("its bytes are no text") }, _ => null);

        var failed = await Assert.ThrowsAsync<VersionNotBoundException>(() => CodeGraphResolvers.BindVersionAsync(new ToyResolver([], also: "twin"), version, TestContext.Current.CancellationToken));

        Assert.Equal("no version of the tree's toy and twin files is bound: one of them was not read: 'a.twin', its bytes are no text", failed.Message);
    }

    /// <summary>
    /// A language is bound by one resolver: two of one, or one that names another before its own, is wiring that cannot be,
    /// refused as the resolvers are put together.
    /// </summary>
    [Fact]
    public void ALanguageTwoResolversBind_IsRefused_NamingBoth()
    {
        var runner = new HarnessFactory().ProcessRunner;

        Assert.StartsWith("the language 'toy' is bound by two resolvers, or twice by one: 'toy' and 'toy'", Assert.Throws<ArgumentException>(() => new CodeGraphResolvers([new ToyResolver([], also: "twin"), new ToyResolver([])], runner)).Message, StringComparison.Ordinal);

        var resolver = new ToyResolver([], also: "twin");
        var resolvers = new CodeGraphResolvers([resolver], runner);

        Assert.Equal((resolver, resolver, null, null), (resolvers.Of("toy"), resolvers.Of("twin"), resolvers.Of("python"), resolvers.Of(null)));
    }

    /// <summary>
    /// A resolver that fails lets go what the projects it bound the code of reach, and never what another resolver's bind says
    /// of a project of its own: that one did not fail. Red where every project's is let go.
    /// </summary>
    [Fact]
    public void AResolverThatFails_LetsGoTheCodeOfItsOwnProjectsAlone()
    {
        var entry = new CodeGraphFileEntry(new string('0', 40), CodeFileStates.Parsed, 1) { Language = "project", Extract = "read", Settings = "read+bound" };
        var tree = new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["its.proj"] = entry, ["other.proj"] = entry });

        var binding = CodeGraphResolvers.Failing(new ToyResolver([]), tree, path => new FileExtract([]) { Built = new ExtractBuilt(path == "its.proj" ? "toy" : "csharp", [], []) }, "it is gone");

        Assert.Equal(["its.proj"], binding.Projects.Keys);
    }

    /// <summary>
    /// A resolver that fails again, saying something else, binds its files to nothing with what it says now: the why a file is
    /// bound to nothing with is told by the file's tag, so the new one replaces the one the graph held.
    /// </summary>
    [Fact]
    public async Task AResolverThatFailsAgain_SayingAnotherWhy_BindsItsFilesToNothingWithTheNewOne()
    {
        var failing = new Failing("the toy toolchain is gone.", "the toy toolchain is broken.");
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(failing);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var first = await CodebaseGraphToolTests.QueriesAsync(tree);
        await tree.SyncAsync();
        var second = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["src/caller.toy is bound by no build: its resolver failed: the toy toolchain is gone"], first.UnreadOf(first.Card("toy:Caller")));
        Assert.Equal(["src/caller.toy is bound by no build: its resolver failed: the toy toolchain is broken"], second.UnreadOf(second.Card("toy:Caller")));
        Assert.Equal(2, failing.Asked);
    }

    /// <summary>
    /// A resolver stopped as it runs stops the sync: a stop is never taken for a failure, so no file is bound to nothing with
    /// it, and the graph holds what it held before.
    /// </summary>
    [Fact]
    public async Task AResolverThatIsStopped_StopsTheSync_AndBindsNoFileToNothing()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        tree.Resolving(new Stopped());
        tree.Write("src/caller.toy", "class Caller\ncall Kept\ncall Kept\n");
        await tree.CommitAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tree.SyncAsync());

        var read = (await tree.ReadOnlyAsync())!;
        var held = new CodebaseGraphQueries(read);

        Assert.Empty(held.UnreadOf(held.Card("toy:Caller")));
        Assert.DoesNotContain(read.Files.Values, entry => entry.Settings?.StartsWith(CodeGraphResolvers.Failed, StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// A resolver whose bind the system aborts - a cancellation nobody gave, on no token - is a resolver that failed: its files
    /// are bound to nothing with its words and the sync goes on, never stopped by a stop nobody gave.
    /// </summary>
    [Fact]
    public async Task AResolverTheSystemAborts_FailsAsAnyFailure_AndTheSyncGoesOn()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Aborted());
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();

        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["src/caller.toy is bound by no build: its resolver failed: the system ended the read"], queries.UnreadOf(queries.Card("toy:Caller")));
    }

    /// <summary>
    /// A resolver that meets a place it cannot see past - as it judges whether what it read moved, or as it binds - fails as
    /// no other failure does: the place passes, as an extractor's does, and the sync raises it as the resolver met it, naming
    /// the place; no file is bound to nothing with it, and the graph holds what it held before.
    /// </summary>
    [Fact]
    public async Task AResolverThatMeetsAnUntoldPlace_AsItJudgesOrBinds_LetsItThrough_AndTheSyncRaisesIt()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        foreach (var judging in new[] { true, false })
        {
            var meeting = new MeetingUntold(judging);
            tree.Resolving(meeting);

            if (!judging)
            {
                tree.Write("src/caller.toy", "class Caller\ncall Kept\ncall Kept\n");
                await tree.CommitAsync();
            }

            var raised = await Assert.ThrowsAsync<UntoldPathException>(() => tree.SyncAsync());
            var read = (await tree.ReadOnlyAsync())!;
            var held = new CodebaseGraphQueries(read);

            Assert.Equal((meeting.Met.Path, meeting.Met.Place, meeting.Met.Why), (raised.Path, raised.Place, raised.Why));
            Assert.Empty(held.UnreadOf(held.Card("toy:Caller")));
            Assert.DoesNotContain(read.Files.Values, entry => entry.Settings?.StartsWith(CodeGraphResolvers.Failed, StringComparison.Ordinal) == true);
        }
    }

    /// <summary>
    /// Each project a resolver says it reads is prepared by the service before it binds - its entry's command run through the
    /// process seam, a toolchain that cannot be started said, not thrown - and what ran is handed it, by the project's path.
    /// </summary>
    [Fact]
    public async Task EachProjectAResolverReads_IsPreparedByTheService_AndWhatRanIsHandedIt()
    {
        var preparing = new Preparing();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(preparing);
        tree.Write("src/shop.toy", "class Shop\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var ran = Assert.Single(preparing.Prepared!);
        Assert.Equal("src/shop.toyproj", ran.Key);
        Assert.EndsWith(Path.Combine("src", "shop.toyproj"), ran.Value.Project, StringComparison.Ordinal);
        Assert.Equal(("toy", $"{Preparing.Program} install {ran.Value.Project}"), (ran.Value.Language, ran.Value.Command));
        Assert.StartsWith($"'{Preparing.Program}' could not be started: ", Assert.IsType<ResolverPrepared.Ran>(ran.Value).Failed, StringComparison.Ordinal);
    }

    /// <summary>
    /// Projects one file prepares together are prepared once, by the command of that file run in its folder, and what ran answers
    /// each of them - one the bind comes to read as well, which runs nothing more; projects each prepared by itself run one each.
    /// </summary>
    [Fact]
    public async Task ProjectsOneFilePrepares_ArePreparedOnce_AndWhatRanAnswersEach()
    {
        var together = new Preparing("toy.lock", "src/a/a.toyproj", "src/b/b.toyproj", "src/c/c.toyproj");
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(together);
        tree.Write("src/shop.toy", "class Shop\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        Assert.Equal(["src/a/a.toyproj", "src/b/b.toyproj", "src/c/c.toyproj"], together.Prepared!.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("toy.lock", Path.GetFileName(Assert.Single(together.Prepared.Values.Select(ran => ran.Project).Distinct(StringComparer.Ordinal))));
        Assert.Equal(1, together.Told);
        Assert.Equal("toy.lock", Path.GetFileName(together.More!.Project));

        var apart = new Preparing(null, "src/a/a.toyproj", "src/b/b.toyproj");
        using var other = await CodebaseGraphTree.CreateAsync();
        other.Resolving(apart);
        other.Write("src/shop.toy", "class Shop\n");
        await other.CommitAsync();
        await other.SyncAsync();

        Assert.Equal(["a.toyproj", "b.toyproj"], apart.Prepared!.OrderBy(ran => ran.Key, StringComparer.Ordinal).Select(ran => Path.GetFileName(ran.Value.Project)));
        Assert.Equal(3, apart.Told);
    }

    /// <summary>
    /// A project a resolver's bind comes to read that its judgement did not name is prepared by the service as each it named
    /// was - its entry's command run through the process seam - and what ran answers the bind
    /// (<see cref="CodeGraphResolveRequest.PrepareAsync"/>).
    /// </summary>
    [Fact]
    public async Task AProjectABindComesToReadThatItsJudgementDidNotName_IsPreparedByTheService_AndWhatRanAnswersIt()
    {
        var preparing = new Preparing();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(preparing);
        tree.Write("src/shop.toy", "class Shop\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var ran = Assert.IsType<ResolverPrepared.Ran>(preparing.More);
        Assert.EndsWith(Path.Combine("src", "more.toyproj"), ran.Project, StringComparison.Ordinal);
        Assert.Equal(("toy", $"{Preparing.Program} install {ran.Project}"), (ran.Language, ran.Command));
        Assert.StartsWith($"'{Preparing.Program}' could not be started: ", ran.Failed, StringComparison.Ordinal);
    }

    /// <summary>
    /// The files a resolver takes as the repository's are those of its language the listing holds and read, whose declarations
    /// the graph links: never generated code it keeps out, nor one it did not read - what a build or a generator wrote is
    /// reached through.
    /// </summary>
    [Fact]
    public void AGeneratedFileTheGraphKeepsOut_IsNoneOfTheFilesAResolverBindsTo()
    {
        var blob = new string('0', 40);
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["src/Shop.cs"] = new(blob, CodeFileStates.Parsed, 1) { Language = "csharp", Extract = "shop" },
            ["src/Shop.g.cs"] = new(blob, CodeFileStates.Generated, 1) { Language = "csharp", Extract = "made" },
            ["src/Unread.cs"] = new(blob, CodeFileStates.TooLarge, 1) { Language = "csharp" },
            ["src/shop.toy"] = new(blob, CodeFileStates.Parsed, 1) { Language = "toy", Extract = "toy" },
        };

        Assert.Equal(["src/Shop.cs"], new CodeGraphTree("root", "place", entries).Linked("csharp"));
    }

    /// <summary>
    /// Which files each resolver binds, kept beside a tree's entries (<see cref="CodeGraphLinkedFiles"/>) and changed by the
    /// paths a change changed alone, is what a look at every entry finds - a file gone, one come, one the graph now keeps out,
    /// one a failure bound to nothing, a project whose own code a failure let go, for the resolver that failed - and a tree that
    /// keeps it answers by it.
    /// </summary>
    [Fact]
    public void WhichFilesEachResolverBinds_ChangedByAChange_IsWhatALookAtEveryEntryFinds()
    {
        var blob = new string('0', 40);
        var before = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["a.cs"] = Parsed("csharp"),
            ["b.cs"] = Parsed("csharp"),
            ["c.toy"] = Parsed("toy"),
            ["e.proj"] = Parsed("project") with { Settings = "read+bound" },
        };
        var after = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["a.cs"] = new(blob, CodeFileStates.Generated, 1) { Language = "csharp", Extract = "made" },
            ["c.toy"] = Parsed("toy") with { Settings = CodeGraphResolvers.Failed + "why" },
            ["d.cs"] = Parsed("csharp"),
            ["e.proj"] = Parsed("project") with { Settings = $"read+{CodeGraphResolvers.Failed}toy:why" },
        };
        var kept = new CodeGraphTree("root", "place", after)
        {
            LinkedFiles = CodeGraphLinkedFiles.Of(before).With([("a.cs", before["a.cs"], after["a.cs"]), ("b.cs", before["b.cs"], null), ("c.toy", before["c.toy"], after["c.toy"]), ("d.cs", null, after["d.cs"]), ("e.proj", before["e.proj"], after["e.proj"])]),
        };
        var looked = new CodeGraphTree("root", "place", after);

        Assert.Equal(("d.cs", "c.toy", "", "c.toy,e.proj"), (string.Join(',', kept.Linked("csharp")), string.Join(',', kept.Linked("toy")), string.Join(',', kept.Failing("csharp")), string.Join(',', kept.Failing("toy"))));
        Assert.Equal(("d.cs", "c.toy", "", "c.toy,e.proj"), (string.Join(',', looked.Linked("csharp")), string.Join(',', looked.Linked("toy")), string.Join(',', looked.Failing("csharp")), string.Join(',', looked.Failing("toy"))));
        Assert.Empty(kept.Linked("python"));

        CodeGraphFileEntry Parsed(string language) => new(blob, CodeFileStates.Parsed, 1) { Language = language, Extract = "read" };
    }

    /// <summary>
    /// The digest a resolver knows a tree by moves with each file's path, blob and language, with what the resolver answered of its own files and with a project's tag, and never with what another resolver answered
    /// of its files; and is the same whether made of every entry or of what changed. Red where a tag of another language's file moves it, or where one of its own does not.
    /// </summary>
    [Fact]
    public void TheDigestAResolverKnowsATreeBy_IsMovedByWhatItReads_AndNotByWhatAnotherAnswered()
    {
        var entries = new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal)
        {
            ["a.cs"] = Of("csharp", "bound:one"),
            ["b.py"] = Of("python", null),
            ["c.md"] = Of("markdown", "shape"),
            ["d.csproj"] = Of("xml", "shape+bound:one"),
        };

        Assert.False(Moves("b.py", Of("python", "pyright:1:one")));
        Assert.False(Moves("c.md", Of("markdown", "other")));
        Assert.True(Moves("a.cs", Of("csharp", "bound:two")));
        Assert.True(Moves("d.csproj", Of("xml", "shape+bound:two")));
        Assert.True(Moves("b.py", Of("python", null) with { Blob = new string('1', 40) }));
        Assert.True(Moves("b.py", Of("toy", null)));
        Assert.True(Moves("b.py", null));

        bool Moves(string path, CodeGraphFileEntry? now)
        {
            var (before, after) = (CodeGraphLinkedFiles.Of(entries), new Dictionary<string, CodeGraphFileEntry>(entries, StringComparer.Ordinal));

            if (now is null)
            {
                after.Remove(path);
            }
            else
            {
                after[path] = now;
            }

            var made = CodeGraphLinkedFiles.Of(after).DigestFor(["csharp", "razor"]);
            Assert.Equal(made, before.With([(path, entries[path], now)]).DigestFor(["razor", "csharp"]));
            return made != before.DigestFor(["csharp", "razor"]);
        }

        static CodeGraphFileEntry Of(string language, string? settings) => new(new string('0', 40), CodeFileStates.Parsed, 1) { Language = language, Extract = "read", Settings = settings };
    }

    /// <summary>
    /// A project's tag in the service's failed: space that names no language - one a build that took a resolver's tag unchecked
    /// may have written - is read as a project no failure let go, never a throw that ends every sync while the entry stands; one
    /// that names a language is that resolver's, and one outside the space no one's. Red where the reader cuts the tag by where
    /// a language would end without asking whether one is there.
    /// </summary>
    [Theory]
    [InlineData("read+failed:", null)]
    [InlineData("read+failed:x", null)]
    [InlineData("read+failed::x", null)]
    [InlineData("read+failed:toy:x", "toy")]
    [InlineData("read+bound:x", null)]
    public void AProjectsTagInTheServicesSpace_IsReadAsTheFailureOfTheLanguageItNames_OrOfNone(string settings, string? language)
    {
        var entry = new CodeGraphFileEntry(new string('0', 40), CodeFileStates.Parsed, 1) { Language = "project", Extract = "read", Settings = settings };

        Assert.Equal(language, CodeGraphResolvers.FailedBy(entry));
        Assert.Equal(language is null ? "" : "e.proj", string.Join(',', new CodeGraphTree("root", "place", new Dictionary<string, CodeGraphFileEntry>(StringComparer.Ordinal) { ["e.proj"] = entry }).Failing("toy")));
    }

    /// <summary>
    /// The units a resolver tells of a file are made only as the contract reads them, by the type itself and never by each
    /// resolver: told units name one at least, each by a name once, and see each of their own, each once, where they say
    /// what they see; a file read alone or of units untold names none, and what it may be bound to is not said - so no
    /// answer's parts say two things, one of them read and the other dropped in silence.
    /// </summary>
    [Fact]
    public void TheUnitsAResolverTells_AreMadeOnlyAsTheContractReadsThem()
    {
        var told = CodeGraphUnits.Told(["Shop", "Shop.Core"], ["Shop", "Shop.Core", "Shop.Data"]);
        var whole = CodeGraphUnits.Told(["Shop"], null);
        var untold = CodeGraphUnits.UntoldFor("no project holds it");

        Assert.Equal(["Shop", "Shop.Core"], told.Names);
        Assert.Equal(["Shop", "Shop.Core", "Shop.Data"], told.Sees);
        Assert.Null(told.Untold);
        Assert.Equal(["Shop"], whole.Names);
        Assert.Null(whole.Sees);
        Assert.Null(whole.Untold);
        Assert.Empty(untold.Names);
        Assert.Null(untold.Sees);
        Assert.Equal("no project holds it", untold.Untold);
        Assert.Empty(CodeGraphUnits.Alone.Names);
        Assert.Null(CodeGraphUnits.Alone.Sees);
        Assert.Null(CodeGraphUnits.Alone.Untold);
        Assert.Equal(
            "the unit 'Shop.Core' is not among those its file sees, which hold each of its own (Parameter 'sees')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told(["Shop", "Shop.Core"], ["Shop"])).Message);
        Assert.Equal(
            "a file told its units names one at least; one no build binds is read alone (Parameter 'names')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told([], ["Shop"])).Message);
        Assert.Equal(
            "the unit 'Shop' is named twice (Parameter 'names')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told(["Shop", "Shop"], null)).Message);
        Assert.Equal(
            "a unit is named by a blank name (Parameter 'names')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told(["Shop", " "], null)).Message);
        Assert.Equal(
            "a unit is seen by a blank name (Parameter 'sees')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told(["Shop"], ["Shop", ""])).Message);
        Assert.Equal(
            "the unit 'Shop.Data' is seen twice (Parameter 'sees')",
            Assert.Throws<ArgumentException>(() => CodeGraphUnits.Told(["Shop"], ["Shop", "Shop.Data", "Shop.Data"])).Message);
    }

    /// <summary>A resolver whose answer <paramref name="shape"/> makes of what <paramref name="inner"/> answers.</summary>
    private sealed class Shaped(ICodeGraphResolver inner, Func<IReadOnlyDictionary<string, CodeGraphBoundFile>, IReadOnlyDictionary<string, CodeGraphBoundFile>> shape) : ICodeGraphResolver
    {
        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => shape(await inner.BindAsync(request, cancellationToken));
    }

    /// <summary>A toy resolver that keeps what each ask of the generators its projects' builds run was handed and what it answered, and gives no file otherwise.</summary>
    private sealed class Telling(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        public List<(string Root, CodeGraphGenerated? Told, IReadOnlyList<string> Files, IReadOnlyList<string> Changed, bool Comparing)> Asked { get; } = [];

        public List<CodeGraphGenerated> Answered { get; } = [];

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        /// <summary>What its judgement says from now on, in place of the resolver's it passes through; the resolver's where null.</summary>
        public CodeGraphJudgement? Judging { get; set; }

        /// <summary>What each bind fails saying from now on; none fails where null.</summary>
        public string? Fails { get; set; }

        /// <summary>The ask memory runs out in from now on, by its name; none where null.</summary>
        public string? Short { get; set; }

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
            => Short == nameof(JudgeAsync) ? throw new OutOfMemoryException() : Judging is { } judging ? Task.FromResult(judging) : inner.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => Short == nameof(BindAsync) ? throw new AggregateException(new InvalidOperationException("one part"), new OutOfMemoryException())
                : Short == nameof(DssHarness.Core.Walks.SideBySide) ? throw new InvalidOperationException($"{DssHarness.Core.Walks.SideBySide.Each<int, int>([.. Enumerable.Range(0, 32)], file => file == 9 ? throw new OutOfMemoryException() : file, cancellationToken, 4).Length} files bound")
                : Fails is { } why ? throw new InvalidOperationException(why) : inner.BindAsync(request, cancellationToken);

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            if (Short == nameof(GeneratingAsync))
            {
                throw new OutOfMemoryException();
            }

            Asked.Add((request.Tree.Root, request.Told, [.. request.Files.Keys.Order(StringComparer.Ordinal)], [.. request.Changed.Order(StringComparer.Ordinal)], request.Comparing));
            Answered.Add(new CodeGraphGenerated(new Dictionary<string, CodeGraphFile>(StringComparer.Ordinal)));
            return Task.FromResult(Answered[^1]);
        }
    }

    /// <summary>A resolver that passes each ask through to <paramref name="inner"/>, keeping the change each judgement was told (<see cref="CodeGraphTree.Changed"/>), in order.</summary>
    private sealed class Recording(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        public ICodeGraphResolver Inner => inner;

        public List<IReadOnlySet<string>?> Changed { get; } = [];

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            Changed.Add(tree.Changed);
            return inner.JudgeAsync(tree, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => inner.BindAsync(request, cancellationToken);

        /// <summary>The telling each telling of the generators it was asked for was handed to follow, in order; null where none.</summary>
        public List<CodeGraphGenerated?> Told { get; } = [];

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            Told.Add(request.Told);
            return inner.GeneratingAsync(request, cancellationToken);
        }

        /// <summary>Each place the service told it it dropped, in order.</summary>
        public List<string> DroppedPlaces { get; } = [];

        public void Dropped(string place) => DroppedPlaces.Add(place);

        /// <summary>The files of each version it was asked to bind, by their paths in order, each with its text; null of one the version holds none of.</summary>
        public List<string> Versions { get; } = [];

        public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
        {
            Versions.Add(string.Join('|', version.Texts.OrderBy(text => text.Key, StringComparer.Ordinal).Select(text => $"{text.Key}={text.Value.Read ?? "none"}")));
            return inner.BindVersionAsync(version, cancellationToken);
        }
    }

    /// <summary>
    /// A resolver that binds as <paramref name="inner"/> does, but, told a change, judges the tree whole saying
    /// <see cref="Judged"/>, and tells its bind's whole fallback by <see cref="Bound"/> and then another why.
    /// </summary>
    private sealed class SayingWhole(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        public const string Judged = "the toy judged whole";

        public const string Bound = "the toy bound whole";

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            var judged = await inner.JudgeAsync(tree, cancellationToken);
            return tree.Changed is null ? judged : new CodeGraphJudgement(judged.Projects) { Whole = Judged };
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Changed is not null)
            {
                request.BoundWhole(Bound);
                request.BoundWhole("a later why");
            }

            return inner.BindAsync(request, cancellationToken);
        }

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default) => inner.GeneratingAsync(request, cancellationToken);
    }

    /// <summary>A resolver of the toy language whose toolchain reads <c>page</c> files too, and whose projects end in <c>.proj</c>, that keeps what it is asked, in order, and answers nothing.</summary>
    private sealed class Asked : ICodeGraphResolver
    {
        /// <summary>What it was asked, in order.</summary>
        public List<string> Of { get; } = [];

        public string Language => "toy";

        public IReadOnlyList<string> Reads => ["page"];

        public string ProjectEnding => ".proj";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            Of.Add("judge");
            return Task.FromResult(new CodeGraphJudgement([]));
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Of.Add("bind");
            return Task.FromResult<IReadOnlyDictionary<string, CodeGraphBoundFile>>(new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal));
        }

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            Of.Add("generating");
            return Task.FromResult(CodeGraphGenerated.None);
        }

        public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(CodeGraphTree tree, Func<string, FileExtract?> held, IReadOnlySet<string> changed, CancellationToken cancellationToken = default)
        {
            Of.Add("units");
            return Task.FromResult<Func<string, CodeGraphUnits>>(_ => CodeGraphUnits.Alone);
        }
    }

    /// <summary>
    /// A resolver that passes each ask through to <paramref name="inner"/> but a telling of the generators: told of each, with
    /// what its project <c>build/one.proj</c> was handed as, it fails as <see cref="Failure"/> says, else gives each project -
    /// a file whose name ends with <c>.proj</c> - no generator, in a telling of its own. Where <see cref="Moved"/> says so, it
    /// judges that what it read of that project moved, though no file of the tree did.
    /// </summary>
    private sealed class TellingGenerators(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        /// <summary>What each telling throws; null where each tells.</summary>
        public Exception? Failure { get; set; }

        /// <summary>Why each telling handed one to follow cannot follow it, and tells every project; null where each follows.</summary>
        public string? Unfollowed { get; set; }

        /// <summary>Whether its judgement finds that what it read of its project moved.</summary>
        public bool Moved { get; set; }

        /// <summary>What is looked at as each bind begins; null for nothing.</summary>
        public Action? Binding { get; set; }

        /// <summary>The telling each ask was handed to follow, and the generators the project held, in order.</summary>
        public List<(CodeGraphGenerated? Told, IReadOnlyList<string>? Generators)> Asked { get; } = [];

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
            => Moved ? Task.FromResult(new CodeGraphJudgement(["build/one.proj"])) : inner.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Binding?.Invoke();
            return inner.BindAsync(request, cancellationToken);
        }

        public bool IsProjectFile(CodeGraphFile file) => file.Path.EndsWith(ProjectEnding, StringComparison.Ordinal);

        public string ProjectEnding => ".proj";

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            Asked.Add((request.Told, request.Files.GetValueOrDefault("build/one.proj")?.Generators));

            if (request.Told is not null && Unfollowed is { } why)
            {
                request.ToldWhole(why);
            }

            return Failure is not null
                ? throw Failure
                : Task.FromResult(new CodeGraphGenerated(request.Files.Values.Where(file => IsProjectFile(file) && file.Generators is not null).ToDictionary(file => file.Path, file => file with { Generators = null }, StringComparer.Ordinal)));
        }
    }

    /// <summary>
    /// A resolver that binds as <paramref name="inner"/> does and whose builds run no generator, of the projects whose names end
    /// with <c>.proj</c>: told of each asking, it answers <see cref="CodeGraphGenerated.None"/>, the answer of one that tells none.
    /// </summary>
    private sealed class TellsNone(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        /// <summary>What each asking of its telling was handed, in order.</summary>
        public List<CodeGraphGenerating> Asked { get; } = [];

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default) => inner.BindAsync(request, cancellationToken);

        public string ProjectEnding => ".proj";

        public bool TellsOfGenerators(CodeGraphFile file) => true;

        public Task<CodeGraphGenerated> GeneratingAsync(CodeGraphGenerating request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(CodeGraphGenerated.None);
        }
    }

    /// <summary>
    /// A resolver that keeps a record of what its toolchain read outside the tree (<see cref="Outside"/>) under its place, naming
    /// the tree its bind bound, as that is once it holds the answer (<see cref="CodeGraphTree.DigestWith"/>), and judges by it alone: its one project read again where no
    /// record is there or the outside moved since, and what it judged by kept of another tree where the record names another
    /// tree than the one judged (<see cref="CodeGraphJudgement.KeptOfAnother"/>). What the outside gives moved, each reference it
    /// binds is bound to nothing. Where told to stop, its bind stops once its record is written.
    /// </summary>
    private sealed class KeepingRecords(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        /// <summary>What its toolchain reads outside the tree.</summary>
        public string Outside { get; set; } = "kept";

        /// <summary>What its next bind throws once its record is written; null where it binds.</summary>
        public Exception? Stop { get; set; }

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            var record = File.Exists(RecordOf(tree.Place)) ? File.ReadAllText(RecordOf(tree.Place)).Split('\n') : null;
            return Task.FromResult(new CodeGraphJudgement(record?[0] == Outside ? [] : ["src/a.toy"]) { KeptOfAnother = record?[1] != tree.DigestFor([Language]) });
        }

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            // Records of another tree than the one the change is of tell nothing of what the change left: every file is answered.
            var record = File.Exists(RecordOf(request.Place)) ? File.ReadAllText(RecordOf(request.Place)).Split('\n') : null;
            var asked = record?[1] == request.Tree.SinceDigest ? request : request with { Tree = request.Tree with { Changed = null } };
            var bound = await inner.BindAsync(asked, cancellationToken);
            Directory.CreateDirectory(request.Place);
            var answer = Outside == "kept" ? bound
                : bound.ToDictionary(
                    pair => pair.Key,
                    pair => new CodeGraphBoundFile(pair.Value.Extract with { References = [.. pair.Value.Extract.References.Select(reference => reference with { Targets = [] })] }, $"{pair.Value.Tag}:{Outside}"),
                    StringComparer.Ordinal);
            File.WriteAllText(RecordOf(request.Place), $"{Outside}\n{request.Tree.DigestWith([Language], answer)}");

            if (Stop is { } stop)
            {
                Stop = null;
                throw stop;
            }

            return answer;
        }

        private static string RecordOf(string place) => Path.Combine(place, "outside.txt");
    }

    /// <summary>A resolver that passes each ask through to <paramref name="inner"/>, but answers each version's bind as <paramref name="answered"/> makes it of the files it holds.</summary>
    private sealed class VersionAnswering(ICodeGraphResolver inner, Func<IReadOnlyDictionary<string, FileExtract>, IReadOnlyDictionary<string, FileExtract>> answered) : ICodeGraphResolver
    {
        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => inner.JudgeAsync(tree, cancellationToken);

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => inner.BindAsync(request, cancellationToken);

        public Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(version);
            return Task.FromResult(answered(version.Texts.Keys.Where(path => version.Held(path) is not null).ToDictionary(path => path, path => version.Held(path)!, StringComparer.Ordinal)));
        }
    }

    /// <summary>A toy resolver whose toolchain is gone: every bind fails, counted, saying the next of <paramref name="whys"/> - the last once each is said - or that the toolchain is gone.</summary>
    private sealed class Failing(params string[] whys) : ICodeGraphResolver
    {
        public int Asked { get; private set; }

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement([]));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Asked++;
            throw new InvalidOperationException(whys.Length == 0 ? "the toy toolchain is gone." : whys[Math.Min(Asked, whys.Length) - 1]);
        }
    }

    /// <summary>A resolver that passes each ask through to <paramref name="inner"/>, but for its next judgement once armed (<see cref="Armed"/>), which throws as a toolchain that broke once does.</summary>
    private sealed class FailingOnce(ICodeGraphResolver inner) : ICodeGraphResolver
    {
        /// <summary>Whether its next judgement throws; disarmed as it throws.</summary>
        public bool Armed { get; set; }

        public string Language => inner.Language;

        public IReadOnlyList<string> Languages => inner.Languages;

        public IResolverPreparationEntry? Preparation => inner.Preparation;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Armed = false;
                throw new InvalidOperationException("the toy toolchain broke once.");
            }

            return inner.JudgeAsync(tree, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => inner.BindAsync(request, cancellationToken);
    }

    /// <summary>A toy resolver stopped as it binds: every bind throws the stop a cancelled sync throws.</summary>
    private sealed class Stopped : ICodeGraphResolver
    {
        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement([]));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => throw new OperationCanceledException("the sync was stopped.", new CancellationToken(canceled: true));
    }

    /// <summary>A toy resolver whose every bind the system aborts: a cancellation on no token, as the runtime raises the abort of a call.</summary>
    private sealed class Aborted : ICodeGraphResolver
    {
        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement([]));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => throw new OperationCanceledException("the system ended the read.");
    }

    /// <summary>A toy resolver that meets a place it cannot see past: as it judges what it read, where <paramref name="judging"/>, and as it binds.</summary>
    private sealed class MeetingUntold(bool judging) : ICodeGraphResolver
    {
        /// <summary>What it meets, as a walk raises it.</summary>
        public UntoldPathException Met { get; } = new("src/caller.toy", "src", UntoldPast.Why);

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
            => judging ? throw Met : Task.FromResult(new CodeGraphJudgement([]));

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => throw Met;
    }

    /// <summary>
    /// A toy resolver of one project, never ready, prepared by a program no machine has, whose bind comes to read another
    /// project its judgement did not name (<c>src/more.toyproj</c>); what the service handed it kept.
    /// </summary>
    private sealed class Preparing(string? unit = null, params string[] projects) : ICodeGraphResolver, IResolverPreparationEntry
    {
        /// <summary>The program its preparation runs, which no machine has.</summary>
        public const string Program = "dss-harness-toy-installer-of-no-machine";

        public IReadOnlyDictionary<string, ResolverPrepared>? Prepared { get; private set; }

        /// <summary>What preparing the project its bind came to read ran, as the service answered it.</summary>
        public ResolverPrepared? More { get; private set; }

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => this;

        public IReadOnlyDictionary<string, string> Environment { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default) => Task.FromResult(new CodeGraphJudgement(projects.Length == 0 ? ["src/shop.toyproj"] : projects));

        /// <summary>Each project by itself, but by the one file of the root the resolver was given, where it was given one.</summary>
        public string UnitOf(string project, string root) => unit is null ? project : Path.Combine(root, unit);

        public Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<string> StandingAsync(string project, CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);

        /// <summary>How many times it was asked for the command that prepares one.</summary>
        public int Told { get; private set; }

        public Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default)
        {
            Told++;
            return Task.FromResult<ResolverCommand>(new ResolverCommand.Told(Program, ["install", project]));
        }

        public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Prepared = request.Prepared;
            More = (await request.PrepareAsync(["src/more.toyproj"], cancellationToken)).GetValueOrDefault("src/more.toyproj");
            return await new ToyResolver([]).BindAsync(request, cancellationToken);
        }
    }

    /// <summary>
    /// A resolver that fails as it judges what it read, on a tree where nothing changed, fails as one that fails as it binds:
    /// each file of its language is bound to nothing with what it said - the sync not ended, the resolver's bind not asked -
    /// while the other languages bind on; and it is judged and bound again at the next sync.
    /// </summary>
    [Fact]
    public async Task AResolverThatFailsJudgingWhetherWhatItReadMoved_BindsEachFileOfItsLanguageToNothing_WithWhy_AndTheOtherLanguagesBindOn()
    {
        var judging = new Judging();
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([]), judging);
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/caller.toy", "class Caller\ncall Kept\n");
        tree.Write("docs/guide.md", "# Guide\n\nRead it.\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        judging.Throws = true;
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["docs/guide.md is bound by no build: its resolver failed: the guide's toolchain cannot say what it read"], queries.UnreadOf(queries.Card("markdown:docs/guide.md#Guide")));
        Assert.Equal(1, judging.Asked);
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Caller")));
        Assert.Equal(1, Made(queries, "toy:Kept"));

        await tree.SyncAsync();
        queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(2, judging.Asked);
        Assert.Empty(queries.UnreadOf(queries.Card("markdown:docs/guide.md#Guide")));
    }

    /// <summary>A resolver of the markdown files that binds each as it is held, counted, and whose next judgement of what it read throws once set to.</summary>
    private sealed class Judging : ICodeGraphResolver
    {
        public bool Throws { get; set; }

        public int Asked { get; private set; }

        public string Language => "markdown";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            if (Throws)
            {
                Throws = false;
                throw new InvalidOperationException("the guide's toolchain cannot say what it read.");
            }

            return Task.FromResult(new CodeGraphJudgement([]));
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
        {
            Asked++;
            var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);

            foreach (var path in request.Tree.Linked(Language))
            {
                var extract = request.Held(path)!;

                // What the graph holds of a file is what it last bound: a binding to nothing before is no mark of this one.
                bound[path] = new CodeGraphBoundFile(
                    extract with
                    {
                        Bound = true,
                        References = [.. extract.References.Select(reference => reference with { Targets = [] })],
                        Dynamic = [.. extract.Dynamic.Where(mark => mark.Kind != CodeGraphResolverMarks.Unbound)],
                    },
                    "bound:markdown");
            }

            return Task.FromResult<IReadOnlyDictionary<string, CodeGraphBoundFile>>(bound);
        }
    }

    /// <summary>
    /// An answer tagged with the service's own tag of a file it binds to nothing - one beginning failed: - or with no tag is
    /// refused, bound to nothing with why, as any refused answer: a resolver's binding is never read as the service's failure,
    /// and none is linked by the names it writes.
    /// </summary>
    [Fact]
    public async Task AnAnswerTaggedWithTheServicesFailedTag_OrWithNoTag_IsBoundToNothing_WithWhy()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new Shaped(new ToyResolver([]), answer => answer.ToDictionary(
            file => file.Key,
            file => file.Key switch
            {
                "src/failed.toy" => file.Value with { Tag = CodeGraphResolvers.Failed + "mine" },
                "src/untagged.toy" => file.Value with { Tag = "" },
                _ => file.Value,
            },
            StringComparer.Ordinal)));
        tree.Write("src/kept.toy", "class Kept\n");
        tree.Write("src/failed.toy", "class Failed\ncall Kept\n");
        tree.Write("src/untagged.toy", "class Untagged\ncall Kept\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal([$"src/failed.toy is bound by no build: its resolver's binding of it is refused: {CodeGraphResolvers.NotOwnTag}"], queries.UnreadOf(queries.Card("toy:Failed")));
        Assert.Equal([$"src/untagged.toy is bound by no build: its resolver's binding of it is refused: {CodeGraphResolvers.NotOwnTag}"], queries.UnreadOf(queries.Card("toy:Untagged")));
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Kept")));
        Assert.Equal(0, Made(queries, "toy:Kept"));
    }

    /// <summary>
    /// What a sync judged of a tree told its change since the entries its link follows (<see cref="CodeGraphTree.Since"/>) is
    /// kept and compared by that change alone (<see cref="ResolverPreparation.JudgedAsync"/>): in trees of 1000, 2000 and 3000
    /// files, keeping a judgement and taking it for the bind take as many steps, the resolver asked once; a path either change
    /// names that holds what it held as judged - or, named by the bind's change alone, the entry it held before - keeps the
    /// judgement; one whose entry moved after it, or a tree told its change since other entries alike, is judged again.
    /// </summary>
    [Fact]
    public async Task WhatASyncJudgedOfATreeByItsChange_IsKeptAndComparedByThatChangeAlone_WhateverTheTreeHolds()
    {
        var steps = new List<long>();
        using var build = new MsbuildDouble();

        foreach (var size in new[] { 1000, 2000, 3000 })
        {
            var since = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, Enumerable.Range(0, size).Select(at => KeyValuePair.Create($"src/f{at}.toy", Entry($"b{at}"))));
            var now = since.SetItem("src/f0.toy", Entry("moved"));
            var judging = new JudgedCounting();
            var preparation = new ResolverPreparation(build);

            steps.Add(await Work.CountedAsync(async () =>
            {
                await preparation.JudgedAsync(judging, Changed(now, since, "src/f0.toy"), TestContext.Current.CancellationToken);
                await preparation.TakeAsync(judging, Changed(now, since, "src/f0.toy", "src/f1.toy"), TestContext.Current.CancellationToken);
            }));

            Assert.Equal(1, judging.Asked);
        }

        Assert.Equal(steps[0], steps[1]);
        Assert.Equal(steps[0], steps[2]);

        var before = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create("src/a.toy", Entry("a")), KeyValuePair.Create("src/b.toy", Entry("b"))]);
        var edited = before.SetItem("src/a.toy", Entry("a2"));
        var counted = new JudgedCounting();
        var kept = new ResolverPreparation(build);

        await kept.JudgedAsync(counted, Changed(edited, before, "src/a.toy"), TestContext.Current.CancellationToken);
        await kept.TakeAsync(counted, Changed(edited.SetItem("src/a.toy", Entry("a3")), before, "src/a.toy"), TestContext.Current.CancellationToken);

        Assert.Equal(2, counted.Asked);

        await kept.JudgedAsync(counted, Changed(edited, before, "src/a.toy"), TestContext.Current.CancellationToken);
        await kept.TakeAsync(counted, Changed(edited.SetItem("src/b.toy", Entry("b2")), before, "src/a.toy", "src/b.toy"), TestContext.Current.CancellationToken);

        Assert.Equal(4, counted.Asked);

        await kept.JudgedAsync(counted, Changed(edited, before, "src/a.toy"), TestContext.Current.CancellationToken);
        await kept.TakeAsync(counted, Changed(edited, new Dictionary<string, CodeGraphFileEntry>(before, StringComparer.Ordinal), "src/a.toy"), TestContext.Current.CancellationToken);

        Assert.Equal(6, counted.Asked);

        await kept.JudgedAsync(counted, Changed(edited, before, "src/a.toy"), TestContext.Current.CancellationToken);
        await kept.TakeAsync(counted, Changed(edited, before, "src/a.toy", "src/b.toy"), TestContext.Current.CancellationToken);

        Assert.Equal(7, counted.Asked);

        static CodeGraphFileEntry Entry(string blob) => new(blob, CodeFileStates.Parsed, 1) { Language = "toy" };

        static CodeGraphTree Changed(IReadOnlyDictionary<string, CodeGraphFileEntry> entries, IReadOnlyDictionary<string, CodeGraphFileEntry> since, params string[] changed)
            => new("/tree", "/tree/.resolved", entries) { Changed = changed.ToHashSet(StringComparer.Ordinal), Since = since };
    }

    /// <summary>
    /// What a sync judged of a tree told no change is kept as every file's entry, copied, a step each
    /// (<see cref="JudgedTree.Of"/>): in trees of 10, 20 and 30 files, keeping a judgement takes as many steps as the tree
    /// holds files, the resolver asked once - so a judgement kept whole where its tree was told its change is counted as the
    /// walk of every file it is. Red where the copy is made uncounted.
    /// </summary>
    [Fact]
    public async Task WhatASyncJudgedOfATreeToldNoChange_IsKeptAsEveryFilesEntry_AStepEach()
    {
        using var build = new MsbuildDouble();
        var steps = new List<long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            var entries = Enumerable.Range(0, size).ToDictionary(at => $"src/f{at}.toy", at => new CodeGraphFileEntry($"b{at}", CodeFileStates.Parsed, 1) { Language = "toy" }, StringComparer.Ordinal);
            var tree = new CodeGraphTree("/tree", "/tree/.resolved", entries);
            var judging = new JudgedCounting();
            var preparation = new ResolverPreparation(build);

            steps.Add(await Work.CountedAsync(() => preparation.JudgedAsync(judging, tree, TestContext.Current.CancellationToken)));

            Assert.Equal(1, judging.Asked);
        }

        Assert.Equal([10L, 20L, 30L], steps);
    }

    /// <summary>A toy resolver whose judgement reads nothing again, each judgement asked of it counted.</summary>
    private sealed class JudgedCounting : ICodeGraphResolver
    {
        public int Asked { get; private set; }

        public string Language => "toy";

        public IResolverPreparationEntry? Preparation => null;

        public Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Task.FromResult(new CodeGraphJudgement([]));
        }

        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("a judgement's row binds nothing.");
    }
}
