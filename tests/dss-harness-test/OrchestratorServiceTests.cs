using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>create-orchestrator, delete-orchestrator and list-orchestrator.</summary>
public sealed class OrchestratorServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Where the directory of an orchestrator's agents' worktrees is a link, what it leads to is none of theirs: deleting the
    /// orchestrator is refused (13) with nothing changed, and deleting its agent, in its dry run and its --apply alike, removes
    /// nothing, each naming the link and where it leads - the work there as it was and the agent live. Red where what stands
    /// behind the link is taken for the agent's (AgentWorktrees.StandingAsync, OrchestratorService.DeleteAsync).
    /// </summary>
    /// <param name="reads">Whether the agent only reads, whose tree is removed unfolded.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkAtTheDirectoryOfItsAgentsWorktrees_RefusesItsDeletionAndTheirs_WhatItLeadsToAsItWas(bool reads)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (reads)
        {
            await kit.CreateReadingAgentAsync("a7");
        }
        else
        {
            await kit.CreateAgentAsync("a7");
        }

        var other = Path.Combine(Path.GetDirectoryName(kit.Worktrees)!, "o2");
        Directory.Move(kit.Worktrees, other);
        var work = Path.Combine(other, "a7", "work.txt");
        File.WriteAllText(work, "a week of work\n");
        TestLinks.DirectoryLink(kit.Worktrees, other);
        var said = $"is a link to '{kit.Harness.FileSystem.ResolveLinks(kit.Worktrees)}'";

        var dry = await kit.DeleteAsync("a7", apply: false, discard: true);
        var applied = await kit.DeleteAsync("a7", apply: true, discard: true);
        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused, HarnessExit.Refused), (dry.ExitCode, applied.ExitCode, deleted.ExitCode));
        Assert.Contains(said, string.Join('\n', [dry.Message, .. dry.Details ?? []]), StringComparison.Ordinal);
        Assert.Contains(said, string.Join('\n', [applied.Message, .. applied.Details ?? []]), StringComparison.Ordinal);
        Assert.Equal(
            $"Orchestrator 'o1' was not deleted: '{kit.Worktrees}', the directory of its agents' worktrees, {said}, and nothing a link leads to is taken for its own. "
                + $"Nothing was changed; '{DssHarness.Core.Hosts.ToolPackage.Command} delete-worktree o1 --force' removes the link alone.",
            deleted.Message);
        Assert.Equal(("a week of work\n", AgentStates.Live), (File.ReadAllText(work), kit.Record("a7").State));
        TestLinks.RemoveDirectoryLink(kit.Worktrees);
    }

    /// <summary>
    /// Where an orchestrator's agents' directory, or an agent's directory in it, is a link, what it leads to is none of the
    /// orchestrator's - its evidence, its steps' files and the records of what their children led among it: delete-orchestrator
    /// lists, reads, counts and sweeps nothing it leads to, so nothing there asks for --delete-evidence, and removes the link as
    /// itself, naming it among what went, in a first deletion and in one run again over the mark of one that stopped part way
    /// alike - every file there as it was, the agent's record among them, no record there said by a sweep, and the orchestrator
    /// gone. Red where the deletion counts or sweeps through the link (OrchestrationStore.Agents, OrchestratorLayout.StepRoots,
    /// both through OrchestratorLayout.AgentPlacesIn), empties what it leads to (OrchestratorService.Remove), or does not name it.
    /// </summary>
    /// <param name="whole">Whether the link stands at the agents' directory, rather than at the agent's in it.</param>
    /// <param name="again">Whether the deletion is one run again over the mark of one that stopped part way.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ALinkAtItsAgentsDirectoryOrAnAgents_GoesAsItself_WhatItLeadsToAsItWas(bool whole, bool again)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);

        if (again)
        {
            var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Layout.LogsDirectory);
            var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

            Assert.Equal(HarnessExit.Incomplete, (await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token)).ExitCode);
            Assert.True(File.Exists(kit.Layout.DeletionMarkFile), $"{kit.Layout.DeletionMarkFile} is the mark the deletion run again finishes over");
        }

        var link = whole ? kit.Layout.AgentsDirectory : kit.Layout.AgentDirectory("ag");
        var target = elsewhere.Combine("kept");
        Directory.Move(link, target);
        var agent = whole ? Path.Combine(target, "ag") : target;

        // What the deletion would count as the agent's, and the record of a step's child it would read in a sweep, which does
        // not read: kept behind the link, each none of the orchestrator's.
        Directory.CreateDirectory(Path.Combine(agent, OrchestratorLayout.EvidenceDirectoryName));
        File.WriteAllText(Path.Combine(agent, OrchestratorLayout.EvidenceDirectoryName, "e1.txt"), "measured\n");
        var step = Path.Combine(agent, OrchestratorLayout.StepsDirectoryName, "s1");
        Directory.CreateDirectory(OrchestratorLayout.ChildrenDirectory(step));
        File.WriteAllText(Path.Combine(step, "out.log"), "a step's output\n");
        File.WriteAllText(Path.Combine(OrchestratorLayout.ChildrenDirectory(step), $"kept-by-another{OrchestratorLayout.ChildExtension}"), "not a record\n");
        File.WriteAllText(Path.Combine(agent, "work.txt"), "a week of work\n");
        var before = FilesIn(target);
        TestLinks.DirectoryLink(link, target);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (deleted.ExitCode, deleted.Message));
        Assert.Equal(
            [
                again ? $"removed {kit.Layout.Directory}, whose deletion had begun and stopped part way" : $"removed {kit.Layout.Directory}",
                $"removed '{link}', a link, as itself: nothing it leads to was listed or removed",
            ],
            deleted.Details ?? []);
        Assert.False(Path.Exists(kit.Layout.Directory), $"{kit.Layout.Directory} was left");
        Assert.Contains(Path.Combine(whole ? "ag" : string.Empty, OrchestratorLayout.RecordFileName), before.Select(file => file.Path));
        Assert.Equal(before, FilesIn(target));
        Assert.DoesNotContain("kept-by-another", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "Its agents' directory, and each agent's in it, is asked at its name (`LookedFiles.KindAtName`) by one owner of an agent's place "
                + $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.AgentPlaceAt)}`): by the one listing of a run's agents"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.AgentPlacesIn)}`, which `{nameof(OrchestrationStore)}.{nameof(OrchestrationStore.Agents)}`, "
                + $"`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.StepRoots)}` and the naming of a run's next agent read), and by every reader and writer "
                + "of one agent by its name"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "A link there is no agent, wherever it leads - another orchestrator's agent among it - and nothing it leads to is listed, read, counted or "
                + $"swept; it goes as itself, the answer naming it, in a first deletion and in one run again over its mark alike (`{nameof(OrchestratorService)}.Remove`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A link put at an agent's place while another agent of the orchestrator is emptied is taken as itself, named, and what it
    /// leads to - another run's agent - keeps every byte. Red where each agent is emptied by the place the removal listed first
    /// (OrchestratorService.Remove, without AgentPlace.LinkNow).
    /// </summary>
    [Fact]
    public async Task ALinkPutAtAnAgentsPlace_WhileAnotherIsEmptied_GoesAsItself_WhatItLeadsToAsItWas()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        foreach (var agent in new[] { "ag", "bg" })
        {
            await kit.CreateAgentAsync(agent);
            Assert.True((await kit.DeleteAsync(agent, apply: true, discard: true)).Succeeded);
        }

        var link = kit.Layout.AgentDirectory("bg");
        var target = elsewhere.Combine("bg");
        List<(string Path, string Text)>? before = null;
        var files = new AsAFileGoes(kit.Harness.FileSystem, kit.Layout.AgentRecordFile("ag"), () =>
        {
            Directory.Move(link, target);
            TestLinks.DirectoryLink(link, target);
            before = FilesIn(target);
        });
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, files, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies,
            new OrchestrationStore(files, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (deleted.ExitCode, deleted.Message));
        Assert.Contains($"removed '{link}', a link, as itself: nothing it leads to was listed or removed", deleted.Details ?? []);
        Assert.False(Path.Exists(kit.Layout.Directory), $"{kit.Layout.Directory} was left");
        Assert.NotNull(before);
        Assert.Contains(OrchestratorLayout.RecordFileName, before.Select(file => file.Path));
        Assert.Equal(before, FilesIn(target));
        Assert.Contains(
            Prose.Words("delete-orchestrator asks each agent's place again right before it empties it (`AgentPlace.LinkNow`), and takes a link put there meanwhile as itself, named"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The real file system, save that something happens right before <paramref name="file"/> is first removed.</summary>
    private sealed class AsAFileGoes(DssHarness.Core.FileSystem.IFileSystem inner, string file, Action happens) : PassThroughFileSystem(inner)
    {
        private bool _happened;

        public override void DeleteFile(string path)
        {
            if (!_happened && string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.Ordinal))
            {
                _happened = true;
                happens();
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// What an agent keeps is counted by the place the deletion's own listing of it found: a link put there right after the
    /// listing read its record changes nothing of the refusal that names what is kept. Red where the count asks each agent's
    /// place again (OrchestratorService.DeleteAsync's Kept), whose refusal of the link stands for it.
    /// </summary>
    [Fact]
    public async Task WhatAnAgentKeeps_IsCountedByThePlaceItsListingFound()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(await kit.CreateAgentAsync("ag"), "evidence/run.log", "measured\n");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);

        Task<CommandOutcome> DeleteAsync(LinkForOneLook files) => new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, files, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies,
                    new OrchestrationStore(files, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System)
            .DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        // The listing reads the record last of all; the next look at the agent's place, whoever makes it, is told a link.
        var counting = new LinkForOneLook(kit.Harness.FileSystem, kit.Layout.AgentDirectory("ag"), kit.Layout.AgentRecordFile("ag"));
        var plain = await DeleteAsync(counting);
        Assert.NotNull(counting.AtLastOpening);
        var linked = await DeleteAsync(new LinkForOneLook(kit.Harness.FileSystem, kit.Layout.AgentDirectory("ag"), kit.Layout.AgentRecordFile("ag")) { At = counting.AtLastOpening + 1 });

        Assert.Equal(HarnessExit.Refused, plain.ExitCode);
        Assert.Contains("because it keeps 1 evidence file(s) and 0 transcript file(s) of its agents 'ag'", plain.Message, StringComparison.Ordinal);
        Assert.Equal((plain.ExitCode, plain.Message), (linked.ExitCode, linked.Message));
    }

    /// <summary>
    /// Where an agent's directory of an orchestrator is a link to another orchestrator's agent, that agent is none of the
    /// orchestrator's: a first deletion of it reads no record there, so it is never refused as an agent that cannot be told,
    /// and the link goes as itself, named among what went - the other orchestrator's agent, its record and its evidence as
    /// they were, and still listed as live. Red where the deletion reads the record behind the link
    /// (OrchestrationStore.Agents through OrchestratorLayout.AgentPlacesIn).
    /// </summary>
    [Fact]
    public async Task ALinkAtAnAgentsDirectoryToAnotherOrchestratorsAgent_GoesAsItself_ThatAgentAsItWas()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var created = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", null, null, Token);
        Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        var made = await kit.Harness.AgentService.CreateAsync(kit.Main, "o2", "ag", "model-b", false, null, Token);
        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        var other = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o2");
        Directory.CreateDirectory(other.EvidenceDirectory("ag"));
        File.WriteAllText(Path.Combine(other.EvidenceDirectory("ag"), "e1.txt"), "measured\n");
        var before = FilesIn(other.AgentDirectory("ag"));
        var link = kit.Layout.AgentDirectory("ag");
        TestLinks.DirectoryLink(link, other.AgentDirectory("ag"));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (deleted.ExitCode, deleted.Message));
        Assert.Equal([$"removed {kit.Layout.Directory}", $"removed '{link}', a link, as itself: nothing it leads to was listed or removed"], deleted.Details ?? []);
        Assert.False(Path.Exists(kit.Layout.Directory), $"{kit.Layout.Directory} was left");
        Assert.Equal(before, FilesIn(other.AgentDirectory("ag")));
        Assert.Equal(AgentStates.Live, kit.Harness.OrchestrationStore.ReadAgent(other, "ag")!.State);
    }

    /// <summary>
    /// Where an orchestrator's own directory is a link, what it leads to is none of the orchestrator's: delete-orchestrator
    /// is refused (13) at its door, naming the link and where it leads, before anything is read, marked or swept - in a first
    /// deletion and in one run again over the mark of one that stopped part way alike - every file there as it was, no mark
    /// written, and the link left. Red where the deletion goes on through the link (OrchestratorService.DeleteAsync).
    /// </summary>
    /// <param name="again">Whether the deletion is one run again over the mark of one that stopped part way.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkAtTheOrchestratorsOwnDirectory_RefusesItsDeletion_WhatItLeadsToAsItWas(bool again)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (again)
        {
            var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Layout.LogsDirectory);
            var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

            Assert.Equal(HarnessExit.Incomplete, (await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token)).ExitCode);
            Assert.True(File.Exists(kit.Layout.DeletionMarkFile), $"{kit.Layout.DeletionMarkFile} is the mark the deletion run again finishes over");
        }

        var link = kit.Layout.Directory;
        var target = elsewhere.Combine("kept");
        Directory.Move(link, target);
        File.WriteAllText(Path.Combine(target, "work.txt"), "a week of work\n");
        var before = FilesIn(target);
        TestLinks.DirectoryLink(link, target);
        var said = $"a link to '{kit.Harness.FileSystem.ResolveLinks(link)}'";

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.Refused,
                $"Orchestrator 'o1' was not deleted: '{link}', its directory, is {said}, and nothing a link leads to is taken for its own. "
                + "Nothing was changed; removing the link itself takes the name away, and nothing it leads to."),
            (refused.ExitCode, refused.Message));
        Assert.Contains(OrchestratorLayout.RecordFileName, before.Select(file => file.Path));
        Assert.Equal(again, before.Any(file => string.Equals(file.Path, OrchestratorLayout.DeletionMarkFileName, StringComparison.Ordinal)));
        Assert.Equal(before, FilesIn(target));
        Assert.Equal(DssHarness.Core.FileSystem.PathKind.Link, DssHarness.Core.FileSystem.LookedFiles.KindAtName(kit.Harness.FileSystem, link));
        Assert.Contains(
            Prose.Words(
                "Its own directory under `.orchestrators` is asked at its name first, before anything is read, marked or swept through it: a link there "
                + "refuses the deletion, exit 13, saying where it leads, with nothing changed, in a first deletion and in one run again over its mark alike "
                + $"(`{nameof(OrchestratorService)}.{nameof(OrchestratorService.DeleteAsync)}`)."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        TestLinks.RemoveDirectoryLink(link);
    }

    /// <summary>Every file under <paramref name="directory"/>, by its path there, with what it holds, in ordinal order of the paths.</summary>
    /// <param name="directory">The directory read.</param>
    private static List<(string Path, string Text)> FilesIn(string directory)
        => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(directory, file), Text: File.ReadAllText(file)))
            .OrderBy(file => file.Path, StringComparer.Ordinal)];

    /// <summary>
    /// An orchestrator is its directory under .orchestrators: its record, logs, work and plans directories, where its
    /// agents are kept. Each run of it is a directory of its own beside its agents, holding its own temp and artifacts
    /// directories; run again, it changes only its limit and its session, and refuses another model.
    /// </summary>
    [Fact]
    public async Task AnOrchestrator_IsMadeUnderOrchestrators_AndRunAgainChangesOnlyItsLimitAndSession()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!;

        Assert.Equal("model-a", record.Model);
        Assert.Equal(OrchestratorRecord.DefaultParallel, record.Parallel);
        Assert.True(Directory.Exists(kit.Layout.LogsDirectory));
        Assert.True(Directory.Exists(kit.Layout.PlansDirectory("o1")));
        Assert.True(Directory.Exists(kit.Layout.AgentsDirectory));
        Assert.True(Directory.Exists(kit.Layout.TempDirectory), $"{kit.Layout.TempDirectory} is the run's temporary directories' own");
        Assert.True(Directory.Exists(kit.Layout.ArtifactsDirectory), $"{kit.Layout.ArtifactsDirectory} is the run's artifacts' own");

        var changed = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o1", "model-a", 6, "sess-9", Token);
        var model = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o1", "model-z", null, null, Token);

        Assert.True(changed.Succeeded, OrchestrationKit.Describe(changed));
        Assert.Equal("orchestrator 'o1' now allows at most 6 agent(s) with a worktree at once, where it allowed 4, and records session sess-9", changed.Message);
        Assert.Equal(6, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!.Parallel);
        Assert.Equal(HarnessExit.Refused, model.ExitCode);
    }

    /// <summary>
    /// A create that must make a new orchestrator - a run's start making its own record - is refused where the name is
    /// taken, naming its record, and changes nothing of it, what a create run again would change among it; a name not
    /// taken is made as any create makes one.
    /// </summary>
    [Fact]
    public async Task ACreateThatMustBeNew_IsRefusedWhereTheNameIsTaken_ChangingNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var orchestrators = (IOrchestratorService)kit.Harness.OrchestratorService;
        var before = File.ReadAllText(kit.Layout.RecordFile);

        var taken = await orchestrators.CreateAsync(new OrchestratorCreateRequest(kit.Main, "o1", "model-a", Parallel: 6, Session: "sess-9", MustBeNew: true), Token);
        var fresh = await orchestrators.CreateAsync(new OrchestratorCreateRequest(kit.Main, "o2", "model-a", Parallel: null, Session: null, MustBeNew: true), Token);

        Assert.Equal(HarnessExit.Refused, taken.Outcome.ExitCode);
        Assert.Equal(
            $"run 'o1' exists - '{kit.Layout.RecordFile}' is its record; --run names a new run, and resume-orchestrator o1 goes on with that one. Nothing was changed.",
            taken.Outcome.Message);
        Assert.Equal(OrchestrationReports.RunExists(kit.Layout), taken.Outcome.Message);
        Assert.Null(taken.Facts);
        Assert.Equal(before, File.ReadAllText(kit.Layout.RecordFile));
        Assert.True(fresh.Outcome.Succeeded, OrchestrationKit.Describe(fresh.Outcome));
        Assert.Equal(new OrchestratorCreated("o2", Existed: false, OrchestratorRecord.DefaultParallel, Session: null), fresh.Facts);
    }

    /// <summary>
    /// An orchestrator whose directory git would not ignore is refused: what it keeps is machine-local, and committed it
    /// would travel to every clone.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorGitWouldNotIgnore_IsRefused()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        Directory.CreateDirectory(temp.Combine(".harness-config"));
        harness.WriteConfig(temp.Path, new Core.Configuration.HarnessConfig());

        var refused = await harness.OrchestratorService.CreateAsync(temp.Path, "o1", "model-a", null, null, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("git does not ignore '.orchestrators/o1/agent.json'", refused.Message);
        Assert.False(Directory.Exists(temp.Combine(".orchestrators", "o1")));
    }

    /// <summary>
    /// Plain worktrees and orchestrators share the names under the worktrees root: an orchestrator is not made over a
    /// worktree of its name.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorNamedAsAWorktree_IsRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Assert.True((await kit.Harness.WorktreeService.CreateAsync(kit.Main, "o2", useRandomName: false, Token)).Succeeded);

        var refused = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", null, null, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("is a worktree, and an orchestrator's agents' worktrees are made there", refused.Message);
    }

    /// <summary>
    /// An orchestrator is deleted only once every agent of it is deleted, and the evidence and transcripts its agents kept
    /// go with it only when asked. The temp and artifacts of every run of it go with the run's own directory, which the
    /// deletion takes with the orchestrator's: both are held for the run's life - an artifact is there to be read and
    /// copied for as long as the run is.
    /// </summary>
    [Fact]
    public async Task AnOrchestrator_IsDeletedOnlyOnceItsAgentsAre_AndItsKeptEvidenceOnlyWhenAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(worktree, "evidence/run.log", "measured\n");
        Directory.CreateDirectory(Path.Combine(kit.Layout.TempDirectory, "a-launch"));
        await File.WriteAllTextAsync(Path.Combine(kit.Layout.TempDirectory, "a-launch", "scratch.txt"), "left by a child\n", Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Layout.ArtifactsDirectory, "report.html"), "<html>the run's artifact</html>\n", Token);

        var live = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, live.ExitCode);
        Assert.Contains("its agent(s) 'ag' are not deleted yet", live.Message);

        // The artifact is readable for as long as the run is: the directories are the mechanism, and copying them
        // elsewhere is copying a directory that is there.
        Assert.Equal("<html>the run's artifact</html>\n", await File.ReadAllTextAsync(Path.Combine(kit.Layout.ArtifactsDirectory, "report.html"), Token));

        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);

        var kept = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, kept.ExitCode);
        Assert.Contains("because it keeps 1 evidence file(s) and 0 transcript file(s) of its agents 'ag'", kept.Message);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Layout.Directory));
        Assert.False(Directory.Exists(kit.Layout.TempDirectory), "the run's teardown takes its temp whole");
        Assert.False(Directory.Exists(kit.Layout.ArtifactsDirectory), "the run's teardown takes its artifacts");
        Assert.False(File.Exists(Path.Combine(kit.Layout.ArtifactsDirectory, "report.html")));
        Assert.False(Directory.Exists(kit.Worktrees));
    }

    /// <summary>
    /// A copy of a commit a run's sweep made in the run's temp and never took away - the run cut off before it could -
    /// goes with the orchestrator, and so does what kept its commit alive; of one an earlier version made, a linked worktree, git's record of it: no worktree of
    /// the main checkout is left naming a directory the deletion took.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorsDeletion_TakesAwayTheCopiesItsRunsLeft_AndGitsRecordOfThem()
    {
        using var temp = new TempDirectory();
        CountingProcesses? counted = null;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => counted = new CountingProcesses(inner));
        var commit = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var copy = Path.Combine(kit.Layout.TempDirectory, "sweep-rounds#1.items@0.item-arms");
        var own = kit.Layout.RerunCopy("a1");
        Assert.True((await kit.Harness.WorktreeService.CreateCopyAsync(kit.Main, own, commit, Token)).Succeeded);
        await kit.GitAsync(kit.Main, "worktree", "add", "--quiet", "--detach", copy);
        var recorded = Assert.Single((await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed, worktree => !worktree.IsMain);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(copy), $"{copy} was left behind");
        Assert.False(Directory.Exists(own), $"{own} was left behind");
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(kit.Main, ["for-each-ref", "refs/harness/worktree-base/o1"], Token)).StandardOutput);
        Assert.True((await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed.All(worktree => worktree.IsMain), $"git still records {copy}: {OrchestrationKit.Describe(deleted)}");

        // By git's own text of it: with the directory it was in gone too, some gits know a worktree by nothing else.
        var removals = counted!.Started.Where(started => CountingProcesses.Named(started) == "git worktree" && started.Arguments.Contains("remove")).ToList();
        Assert.NotEmpty(removals);
        Assert.All(removals, removal => Assert.Equal(recorded.Spelled, removal.Arguments[^1]));
    }

    /// <summary>
    /// The mutation workers kept in an agent's worktree are no worktrees below its orchestrator, and nothing a removal
    /// left: the listing says nothing of them, deleting the agent removes them before its worktree, and the orchestrator
    /// then goes with nothing left below it.
    /// </summary>
    [Fact]
    public async Task AnAgentsMutationWorkers_AreKeptInItsWorktree_AndGoWithIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var worker = await WorkerAsync(kit, HarnessLayout.InSlot(worktree, HarnessLayout.MutationsDirectoryName, "357e24cw-1"));

        var listed = await kit.Harness.WorktreeService.ListAsync(kit.Main, Token);

        Assert.Equal(["o1/ag"], listed.Select(listing => listing.Name));
        Assert.DoesNotContain("holds a .git entry", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        // An orchestrator whose agent is not deleted yet is refused, and changes nothing: its agent's workers stay with it.
        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.True(Directory.Exists(worker));

        var agent = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(agent.Succeeded, OrchestrationKit.Describe(agent));
        Assert.Contains(
            agent.Details ?? [],
            line => line.Contains("removed 1 mutation worker(s) kept in it, ", StringComparison.Ordinal) && line.EndsWith($": '{worker}'", StringComparison.Ordinal));
        Assert.False(Directory.Exists(worktree));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Worktrees));
    }

    /// <summary>
    /// A repository somebody made beside an agent's worktree is known to nothing here: the listing
    /// says it as any directory holding a .git entry git records no worktree at, deleting its agent leaves it, and its
    /// orchestrator is not deleted while it is there - deleting it would delete what nothing here can tell - until a
    /// person who has looked in it deletes it by hand.
    /// </summary>
    [Fact]
    public async Task ARepositoryMadeBesideAnAgent_IsAPersonsToDelete_AndHoldsItsOrchestratorUntilThen()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var old = await WorkerAsync(kit, worktree + ".other");

        var listed = await kit.Harness.WorktreeService.ListAsync(kit.Main, Token);

        Assert.Equal(["o1/ag"], listed.Select(listing => listing.Name));
        Assert.Contains(
            $"list-worktree: WARN - 'o1/ag.other' holds a .git entry, and git records no worktree there: {WorktreeInspector.UnrecordedWhy}. "
            + $"It is not listed, and no worktree can be made at its path until it is gone; look inside for anything wanted, then delete '{old}'.",
            kit.Harness.StandardError.ToString(),
            StringComparison.Ordinal);

        var agent = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(agent.Succeeded, OrchestrationKit.Describe(agent));
        Assert.DoesNotContain(agent.Details ?? [], line => line.Contains("mutation worker", StringComparison.Ordinal));
        Assert.True(Directory.Exists(old));

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"Orchestrator 'o1' was not deleted: git records no worktree at '{old}', though it holds a .git entry of its own - {WorktreeInspector.UnrecordedWhy}. "
            + "Look inside it for anything wanted, then delete it. Nothing was changed.",
            refused.Message);
        Assert.True(Directory.Exists(old));
        Assert.True(File.Exists(kit.Layout.RecordFile));

        Directory.Delete(old, recursive: true);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Worktrees));
    }

    /// <summary>
    /// An orchestrator's directory under the worktrees root that cannot be looked in is never read as holding nothing:
    /// the orchestrator is not deleted, nothing is changed, and the deletion ends in the code of a file failure the harness
    /// met, never as git's failing.
    /// </summary>
    [Fact]
    public async Task DeletingAnOrchestrator_WhoseDirectoryUnderTheRootCannotBeLookedIn_ChangesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Worktrees);
        var service = Over(kit, new UnlistableFileSystem(kit.Harness.FileSystem, kit.Worktrees));

        var failure = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token));

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.StartsWith($"'{kit.Worktrees}' could not be looked in: Access to the path '", failure.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(kit.Layout.RecordFile));
        Assert.True(Directory.Exists(kit.Worktrees));
    }

    /// <summary>
    /// A directory under the worktrees root that cannot be looked in once the orchestrator is gone is said as that -
    /// never as empty, which nothing told - and is left where it is, beside the deletion.
    /// </summary>
    [Fact]
    public async Task ADirectoryUnderTheRootThatCannotBeLookedIn_IsSaidAsThat_AndTheOrchestratorIsStillDeleted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Worktrees);
        var service = Over(kit, new CannotTellEmpty(kit.Harness.FileSystem, kit.Worktrees));

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains(
            $"its directory under the worktrees root, '{kit.Worktrees}', is left: whether it is empty could not be told - the disk would not say",
            deleted.Details ?? []);
        Assert.True(Directory.Exists(kit.Worktrees));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// What a run's agents downloaded stays when the run is deleted, and the deletion names where, in its lines and its facts;
    /// what a killed download left begun goes, and with nothing kept the folder goes too, unnamed. An earlier run's of the
    /// same name is neither touched nor named.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingAnOrchestrator_LeavesWhatItsAgentsDownloaded_AndNamesIt(bool kept)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var made = kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!.CreatedAt;
        var folder = DssHarness.Core.Repository.RunDownloads.OfRun(kit.Main, "o1", made);
        var earlier = DssHarness.Core.Repository.RunDownloads.OfRun(kit.Main, "o1", made.AddDays(-1));

        foreach (var each in new[] { folder, earlier })
        {
            each.Take(kit.Harness.FileSystem).Dispose();
        }

        if (kept)
        {
            await File.WriteAllTextAsync(Path.Combine(folder.Directory, "a.zip"), "kept", Token);
        }

        await File.WriteAllTextAsync(Path.Combine(folder.Directory, "download.tmp-0123abcd"), "part", Token);

        var deleted = await Over(kit, kit.Harness.FileSystem).DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal(kept ? $"kept {folder.Directory}, what its agents downloaded" : null, deleted.Details!.SingleOrDefault(line => line.Contains("downloaded", StringComparison.Ordinal)));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: false) { DownloadsKept = kept ? folder.Directory : null }, deleted.Facts);
        Assert.Equal(kept, Directory.Exists(folder.Directory));

        if (kept)
        {
            Assert.Equal([".run", "a.zip"], Directory.GetFiles(folder.Directory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        }

        Assert.True(Directory.Exists(earlier.Directory));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A place the walk cannot see past, met once the orchestrator is deleted whole - looking whether its directory under the
    /// worktrees root is empty - is said beside the deletion, ending 13 naming it: the deletion's lines and facts are kept,
    /// never an answer that nothing was done.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceMetOnceTheOrchestratorIsDeleted_IsSaidBesideTheDeletion_KeepingItsLinesAndFacts()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Worktrees);
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.EnumerateFiles), kit.Worktrees);
        var service = Over(kit, untold);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, deleted.ExitCode);
        Assert.Equal(KnownCauses.AfterWhole(CommandOutcome.Ok("deleted orchestrator 'o1'"), Assert.Single(untold.Raised)).Message, deleted.Message);
        Assert.Contains(deleted.Details!, line => line.StartsWith("removed ", StringComparison.Ordinal));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: false), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
        Assert.True(Directory.Exists(kit.Worktrees));
    }

    /// <summary>
    /// The tree of an agent that only reads, whose removal a place the walk cannot see past stops part way, ends the
    /// orchestrator's deletion refused (13) naming the place - never incomplete (21) - with its record kept to finish it.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_WhoseRemovalAnUntoldPlaceStops_EndsTheDeletionRefusedNamingIt_ItsRecordKept()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.EmptyDirectory), kit.Worktree("rd"));

        var stopped = await Over(kit, untold).DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        var raised = Assert.Single(untold.Raised);
        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Same(raised, stopped.Untold);
        Assert.StartsWith("Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, is still at '", stopped.Message, StringComparison.Ordinal);
        Assert.Contains(KnownCauses.Refusal(raised).Message.TrimEnd('.'), stopped.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(kit.Layout.RecordFile));
        Assert.True(Directory.Exists(kit.Worktree("rd")));
    }

    /// <summary>
    /// The tree of an agent that only reads that delete-worktree refuses to remove - a commit made in it nothing else holds -
    /// leaves the orchestrator's deletion incomplete (21), never ended in the removal's own refusal: the mark of the deletion
    /// was written before it, and the deletion run again goes on from there. The removal's words are said and the tree stands.
    /// Red where the code of a removal that refused ends a deletion that had begun (AgentService.RemovalEnd).
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_WhoseRemovalIsRefused_LeavesTheDeletionIncomplete_ItsMarkDown()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var tree = kit.Worktree("rd");
        await kit.GitAsync(tree, "commit", "--quiet", "--allow-empty", "-m", "nothing else holds it");
        var own = (await kit.Harness.WorktreeService.MeasureDeletionAsync(kit.Main, "o1/rd", deleteEvidence: true, discardUncommitted: true, asItsAgent: true, Token))!;

        var stopped = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, own.ExitCode);
        Assert.Equal(
            (HarnessExit.Incomplete, $"Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, is still at '{tree}' - {ReportText.Sentence(own.Message)} Its record is kept, the mark beside it ({OrchestratorLayout.DeletionMarkFileName}) saying it is being deleted, so 'dssharness delete-orchestrator o1 --delete-evidence' run again once that is dealt with finishes it."),
            (stopped.ExitCode, stopped.Message));
        Assert.Equal(OrchestrationReports.BeingDeleted("o1"), kit.Harness.OrchestrationStore.Gone(kit.Layout));
        Assert.True(Directory.Exists(tree));
    }

    /// <summary>
    /// A run at work in the tree of an agent that only reads keeps the tree and leaves the orchestrator's deletion incomplete
    /// (21), the run named, as any refusal of that removal does; run again once the run has ended, it goes through. Red where
    /// the removal of such a tree asks nothing of the tree's own run lock, which no command held for it.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_ThatARunIsAtWorkIn_LeavesTheDeletionIncomplete_NamingTheRun()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var tree = kit.Worktree("rd");
        var run = RunId.New();

        await using (await kit.Harness.RunLock.AcquireAsync(
            new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main),
            new LockRequest { Host = HostId.Local.ToString(), Tree = tree, Variant = "debug", Scope = LockScope.TreeShared, RunId = run, Command = "test" },
            Token))
        {
            var stopped = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

            Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
            Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, is still at '{tree}' - ", stopped.Message, StringComparison.Ordinal);
            Assert.Contains($"run {run.Value}", stopped.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(tree, "b.txt")));
        }

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(tree));
    }

    /// <summary>
    /// A reading agent's tree that its removal took and that could not be looked at since is never said to be still there, nor
    /// gone: the orchestrator's deletion is incomplete (21), says it may still be there and could not be looked at, and the
    /// removal's own words, that whether it still exists could not be told. Red where a look that failed is read as a tree seen.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_ThatCannotBeLookedAtOnceRemoved_IsNeverSaidToBeStillThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var tree = kit.Worktree("rd");

        var stopped = await Over(kit, new UnlookedAt(kit.Harness.FileSystem, tree, () => !Directory.Exists(tree))).DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, may still be at '{tree}', which could not be looked at - ", stopped.Message, StringComparison.Ordinal);
        Assert.Contains($"could not be told: {UnlookedAt.Why}.", stopped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("is still", stopped.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A reading agent's tree whose removal raised - a place the look at the copies kept in it could not see past - and that then
    /// could not be looked at is never said to be still there, nor gone: it may still be there and could not be looked at, and
    /// why the look failed is said after what the removal raised, on the summary and on the tree's line alike. Red where the look
    /// that failed after a raised removal is said nowhere (AgentService.TreeLeft).
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTree_WhoseRemovalRaised_AndThatCannotBeLookedAt_SaysWhyTheLookFailed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var tree = kit.Worktree("rd");
        var slot = Directory.CreateDirectory(Path.Combine(tree, HarnessLayout.MutationsDirectoryName)).FullName;
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.EnumerateDirectories), slot);

        var stopped = await Over(kit, new UnlookedAt(untold, tree, () => untold.Raised.Count > 0)).DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);
        var look = $"whether its tree '{tree}' is still there cannot be told: {UnlookedAt.Why}";

        Assert.NotEmpty(untold.Raised);
        Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, may still be at '{tree}', which could not be looked at - ", stopped.Message, StringComparison.Ordinal);
        Assert.Contains(look, stopped.Message, StringComparison.Ordinal);
        Assert.Contains(stopped.Details!, line => line.StartsWith($"{WorktreeService.DeleteCommand} o1/rd: ", StringComparison.Ordinal) && line.EndsWith(look, StringComparison.Ordinal));
        Assert.DoesNotContain("is still at", stopped.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The mark of a deletion begun goes down once every refusal is passed and before anything goes, the reading agents' trees
    /// included: a deletion stopped at a reader's tree, the evidence its agents kept still standing, leaves a run that reads as
    /// gone - the one owner of a run gone says it is being deleted, a listing passes it over and a listing of it by name is
    /// refused (13) as being deleted - and run again without --delete-evidence it finishes, what is left of the reader's tree
    /// removed with the rest. Red where the mark is put down only after the readers' trees went (OrchestratorService.Removed),
    /// or where the finish of a marked deletion passes over the readers' trees git still lists.
    /// </summary>
    [Fact]
    public async Task ADeletionStoppedAtAReadersTree_LeavesTheRunBeingDeleted_AndRunAgainFinishesItTheTreeWithIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("rd"), "k1/notes.md", "kept\n");
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.EmptyDirectory), kit.Worktree("rd"));

        var stopped = await Over(kit, untold).DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.StartsWith("Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, is still at '", stopped.Message, StringComparison.Ordinal);
        Assert.EndsWith($" Its record is kept, the mark beside it ({OrchestratorLayout.DeletionMarkFileName}) saying it is being deleted, so 'dssharness delete-orchestrator o1 --delete-evidence' run again once that is dealt with finishes it.", stopped.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(kit.Layout.EvidenceDirectory("rd"), "k1", "notes.md")));
        Assert.True(Directory.Exists(kit.Worktree("rd")));
        Assert.Equal(OrchestrationReports.BeingDeleted("o1"), kit.Harness.OrchestrationStore.Gone(kit.Layout));

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, null, steps: false, questions: false, json: false, Token);
        var named = await kit.Harness.OrchestratorService.ListAsync(kit.Main, "o1", steps: false, questions: false, json: false, Token);

        Assert.Equal((HarnessExit.Success, "no orchestrators"), (listed.ExitCode, listed.Message));
        Assert.Equal((HarnessExit.Refused, OrchestrationReports.BeingDeleted("o1")), (named.ExitCode, named.Message));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Equal("deleted orchestrator 'o1'", deleted.Message);
        Assert.Equal($"removed {kit.Layout.Directory}, whose deletion had begun and stopped part way", deleted.Details![^1]);

        // The removal's own lines beneath its answer, as deleting the agent says them.
        Assert.StartsWith("delete-worktree o1/rd: ", deleted.Details[0], StringComparison.Ordinal);
        Assert.Equal($"  {kit.Worktree("rd")}", deleted.Details[1]);
        Assert.False(Directory.Exists(kit.Worktree("rd")));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A removal of the tree of an agent that only reads that a place the walk cannot see past stopped part way ends the
    /// orchestrator's deletion refused naming the place by what the removal answered, whatever the look at its directory
    /// says - never read as gone, and the orchestrator deleted, where the directory went before the place was met.
    /// </summary>
    [Fact]
    public async Task AReadingAgentsTreeRemoval_StoppedAtAnUntoldPlaceAfterItsDirectoryWent_StillEndsTheDeletionRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(Path.Combine(kit.Worktree("rd"), "evidence"), kit.Worktree("rd"), "this user may not look into");
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.DeleteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<bool>(), Arg.Any<Action?>(), Arg.Any<RemovalRecords?>(), Arg.Any<RunId?>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                Assert.True((await kit.Harness.WorktreeService.DeleteAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<bool>(2), call.ArgAt<bool>(3), call.ArgAt<bool>(4), call.ArgAt<bool>(5), call.ArgAt<Action?>(6), call.ArgAt<RemovalRecords?>(7), call.ArgAt<RunId?>(8), call.ArgAt<CancellationToken>(9))).Succeeded);
                return WorktreeOutcome.Failed(KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"));
            });
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output, worktrees, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Same(untold, stopped.Untold);
        Assert.StartsWith($"Orchestrator 'o1' is not deleted yet: the tree of its agent 'rd', which only reads, is gone from '{kit.Worktree("rd")}', and what else is kept of it did not all go - ", stopped.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(kit.Layout.RecordFile));
        Assert.False(Directory.Exists(kit.Worktree("rd")));
    }

    /// <summary>What hosts keep of the copies the orchestrator's steps ran in goes with it, asked by its own directory, each said among the deletion's lines.</summary>
    [Fact]
    public async Task WhatHostsKeepOfTheOrchestratorsCopies_GoesWithIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Removed = "ssh pi: removed its copy";
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.RemoveCopiesUnderAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(new CopiesLeft([], null)));
        _ = worktrees.RemoveCopiesOnHostsAsync(Arg.Any<HarnessContext>(), kit.Layout.Directory, Arg.Any<RemovalRecords>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([Removed]));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output, worktrees, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Success, deleted.ExitCode);
        Assert.Contains(Removed, deleted.Details!);
    }

    /// <summary>
    /// A copy left under the orchestrator's directory whose taking away a place the walk cannot see past stopped part way is
    /// said among the deletion's lines and the place beside the deletion, ending 13 with its facts kept - never a line of a
    /// deletion that ends 0.
    /// </summary>
    [Fact]
    public async Task ACopyLeftUnderTheOrchestrator_WhoseTakingAwayAnUntoldPlaceStopped_IsSaidBesideTheDeletion_KeepingItsFacts()
        => await ACopyLeftUnderTheOrchestrator_IsSaid(lookOfTheGroupMeetsAPlace: false);

    /// <summary>
    /// The place a copy's taking away met under the orchestrator is the one said beside the deletion, though the look at
    /// whether its directory under the worktrees root is empty then meets a place of its own: the first place met is said,
    /// never one a later look met in its stead.
    /// </summary>
    [Fact]
    public async Task ThePlaceACopysTakingAwayMet_IsSaidBesideTheDeletion_ThoughTheLookAtItsGroupMeetsAnother()
        => await ACopyLeftUnderTheOrchestrator_IsSaid(lookOfTheGroupMeetsAPlace: true);

    /// <summary>
    /// A copy left under the orchestrator whose taking away an untold place stopped, the deletion's end said beside the
    /// place - and, where <paramref name="lookOfTheGroupMeetsAPlace"/>, the look at its directory under the worktrees root
    /// meeting a later place, which is not the one said.
    /// </summary>
    /// <param name="lookOfTheGroupMeetsAPlace">Whether the look at the orchestrator's directory under the worktrees root meets a place.</param>
    private static async Task ACopyLeftUnderTheOrchestrator_IsSaid(bool lookOfTheGroupMeetsAPlace)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(Path.Combine(kit.Layout.Directory, "tmp", "c1"), kit.Layout.Directory, "this user may not look into");
        const string Left = "the copy 'c1' is left: it stopped part way";
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.RemoveCopiesUnderAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(Task.FromResult(new CopiesLeft([Left], untold)));
        Directory.CreateDirectory(kit.Worktrees);
        var later = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.EnumerateFiles), lookOfTheGroupMeetsAPlace ? kit.Worktrees : Path.Combine(kit.Worktrees, "never-looked-at"));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, later, kit.Harness.Platform, kit.Harness.Output, worktrees, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Refused, deleted.ExitCode);
        Assert.Equal(KnownCauses.AfterWhole(CommandOutcome.Ok("deleted orchestrator 'o1'"), untold).Message, deleted.Message);
        Assert.Equal(lookOfTheGroupMeetsAPlace ? 1 : 0, later.Raised.Count);
        Assert.Contains(Left, deleted.Details!);
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: false), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>A disk that will not say which files one directory holds, so not whether it is empty either.</summary>
    private sealed class CannotTellEmpty(DssHarness.Core.FileSystem.IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase)
                ? throw new IOException("the disk would not say.")
                : base.EnumerateFiles(path, recursive);
    }

    /// <summary>Deleting orchestrators over <paramref name="fileSystem"/>, the worktrees below them deleted over it as well.</summary>
    private static OrchestratorService Over(OrchestrationKit kit, DssHarness.Core.FileSystem.IFileSystem fileSystem)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.GitClient,
            fileSystem,
            kit.Harness.Platform,
            kit.Harness.Output,
            new WorktreeService(
                kit.Harness.ContextLoader,
                kit.Harness.GitClient,
                fileSystem,
                kit.Harness.PathBudget,
                kit.Harness.Platform,
                kit.Harness.Output,
                kit.Harness.HostCopies,
                kit.Harness.Local(fileSystem),
                kit.Harness.RunLock,
                kit.Harness.ProcessContext),
            kit.Harness.HostCopies,
            kit.Harness.OrchestrationStore,
            kit.Harness.OrchestrationLog,
            kit.Harness.SessionsOver(fileSystem),
            kit.Harness.Identity,
            TimeProvider.System);

    /// <summary>A mutation worker as a sync makes one: marked as the harness's, a repository of its own, holding a file.</summary>
    private static async Task<string> WorkerAsync(OrchestrationKit kit, string path)
    {
        await kit.Harness.LocalTransport.CreateRootAsync(path, DssHarness.Core.Sync.CopyMark.Complete, Token);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, "main.c"), "int main;");

        return path;
    }

    /// <summary>
    /// delete-orchestrator tells the trees below an orchestrator its reading agents lose from those that stand in its way
    /// with its agents gone over once, into the readers' tree addresses, and the worktrees below once, each told a reader's or
    /// left, however many of each there are: the deletion costs its agents and its worktrees, never their product. The
    /// live agents that only read lose their own trees, one gone already among them, and every other tree below - a deleted
    /// reader's, a writer's, one no agent names - is left. Red where a live reader whose tree git no longer lists is not told,
    /// or each reader looks for its tree among the worktrees below, or each worktree below
    /// looks for its reader among the agents, or the worktrees below are gone over more than once (OrchestrationRules.TreesBelow).
    /// </summary>
    [Fact]
    public void TheTreesBelowADeletion_AreToldFromItsAgentsOnce_HoweverManyOfEach()
    {
        const int Many = 40;
        using var temp = new TempDirectory();
        AgentRecord Agent(string name, string access, string state)
            => new() { Kind = AgentRecord.KindName, Name = name, Orchestrator = "o1", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Access = access, State = state };

        var agents = new CountedList<AgentEntry>([
            .. Enumerable.Range(0, Many).Select(index => new AgentEntry(Placed(temp, $"r{index:D2}"), Agent($"r{index:D2}", AgentRecord.AccessRead, AgentStates.Live), null)),
            new AgentEntry(Placed(temp, "treeless"), Agent("treeless", AgentRecord.AccessRead, AgentStates.Live), null),
            new AgentEntry(Placed(temp, "gone"), Agent("gone", AgentRecord.AccessRead, AgentStates.Deleted), null),
            new AgentEntry(Placed(temp, "w1"), Agent("w1", AgentRecord.AccessWrite, AgentStates.Live), null),
        ]);
        var below = new CountedList<string>([
            .. Enumerable.Range(0, Many).Select(index => WorktreeAddress.Nested("o1", $"r{index:D2}").Name),
            WorktreeAddress.Nested("o1", "gone").Name,
            WorktreeAddress.Nested("o1", "w1").Name,
            WorktreeAddress.Nested("o1", "stray").Name,
        ]);

        var (readers, left) = OrchestrationRules.TreesBelow("o1", agents, below);

        Assert.Equal([.. Enumerable.Range(0, Many).Select(index => $"r{index:D2}"), "treeless"], readers.Select(reader => reader.Name));
        Assert.Equal([WorktreeAddress.Nested("o1", "gone").Name, WorktreeAddress.Nested("o1", "w1").Name, WorktreeAddress.Nested("o1", "stray").Name], left);
        Assert.Equal((agents.Count, below.Count), (agents.Handed, below.Handed));
    }

    /// <summary>The place of agent <paramref name="name"/> of orchestrator <c>o1</c>, of which nothing is there.</summary>
    private static AgentPlace Placed(TempDirectory temp, string name)
        => OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "o1").AgentPlaceAt(new DssHarness.Core.FileSystem.PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create()), name);

    /// <summary>
    /// A link put at an agent's place as its run is listed is that agent's problem alone: list-orchestrator lists the run and
    /// every other agent of it, exit 0, and says of that one the refusal of the link, asking its place no more once its
    /// listing found it. Red where the inventory of a listed agent asks its place again (OrchestratorService.InventoryAsync),
    /// which ends the whole listing refused.
    /// </summary>
    [Fact]
    public async Task ALinkPutAtAnAgentsPlace_AsItsRunIsListed_IsThatAgentsProblem_NeverTheListingsEnd()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        await kit.CreateAgentAsync("bg");
        var harness = kit.Harness;
        var link = kit.Layout.AgentDirectory("ag");

        // Its own listing looks at the name first; the read of its record is the second look, which meets the link.
        var files = new LinkAfterLooks(harness.FileSystem, link, looks: 1);
        var listing = new OrchestratorService(
            harness.ContextLoader,
            harness.GitClient,
            files,
            harness.Platform,
            harness.Output,
            harness.WorktreeService,
            harness.HostCopies,
            new OrchestrationStore(files, harness.Output),
            harness.OrchestrationLog,
            harness.ChildSessions,
            harness.Identity,
            TimeProvider.System);

        var listed = await listing.ListAsync(kit.Main, "o1", steps: false, questions: false, json: false, Token);
        var why = $"No agent of 'o1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, "
            + "written or run through it; remove the link, or put the agent's directory back in its place.";

        Assert.Equal(HarnessExit.Success, listed.ExitCode);
        Assert.Contains(listed.Details ?? [], line => line.Contains(why, StringComparison.Ordinal));
        Assert.Contains(listed.Details ?? [], line => line.Contains("bg", StringComparison.Ordinal) && !line.Contains(link, StringComparison.Ordinal));
    }

    /// <summary>
    /// list-orchestrator tells a run's listed worktrees that name no agent of it with its agents gone over once, however many
    /// agents and worktrees the run has: one run with many agents and as many worktrees of theirs costs them, never their
    /// product, and only the worktree no agent names is said. Red where each listed worktree looks for its agent among the
    /// run's agents (OrchestrationRules.WithNoAgent through Any over them).
    /// </summary>
    [Fact]
    public void ARunsWorktreesWithNoAgent_AreToldFromItsAgentsOnce_HoweverManyOfEach()
    {
        const int Many = 40;
        using var temp = new TempDirectory();
        var agents = new CountedList<AgentEntry>([.. Enumerable.Range(0, Many).Select(index => new AgentEntry(Placed(temp, $"a{index:D2}"), null, "unread"))]);
        (string Agent, string Listed)[] trees =
        [
            .. Enumerable.Range(0, Many).Select(index => ($"a{index:D2}", WorktreeAddress.Nested("o1", $"a{index:D2}").Name)),
            ("stray", WorktreeAddress.Nested("o1", "stray").Name),
        ];

        var unnamed = OrchestrationRules.WithNoAgent(agents, trees);

        Assert.Equal([WorktreeAddress.Nested("o1", "stray").Name], unnamed);
        Assert.Equal(agents.Count, agents.Handed);
    }

    /// <summary>
    /// list-orchestrator reads the listed worktrees once, by the run whose agent each is, and each run takes its own by its
    /// name - its worktrees with no agent and its open agents - so the listing costs the runs and the worktrees, never their
    /// product: each listed worktree handed to it once, however many runs there are. Red where each run reads every listed
    /// worktree again (OrchestratorService.ListAsync's worktrees with no agent and OrchestrationRules.OpenAgents over the
    /// whole listing).
    /// </summary>
    [Fact]
    public async Task TheListing_ReadsTheListedWorktreesOnce_HoweverManyRuns()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        string[] runs = [OrchestrationKit.Orchestrator, "o2", "o3"];

        foreach (var name in runs.Skip(1))
        {
            var created = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, name, "model-a", null, session: null, Token);
            Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        }

        var listed = new CountedList<WorktreeListing>([
            new WorktreeListing("plain", null),
            .. runs.SelectMany(name => new[] { new WorktreeListing(WorktreeAddress.Nested(name, "b").Name, null), new WorktreeListing(WorktreeAddress.Nested(name, "a").Name, null) }),
        ]);
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.ListAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<WorktreeListing>>(listed));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output, worktrees, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var answer = await service.ListAsync(kit.Main, name: null, false, false, json: true, Token);

        Assert.True(answer.Succeeded, OrchestrationKit.Describe(answer));
        var orchestrators = JsonNode.Parse(Assert.Single(answer.Data))!["orchestrators"]!.AsArray();
        Assert.Equal(runs, orchestrators.Select(orchestrator => (string?)orchestrator!["name"]));
        Assert.All(orchestrators, orchestrator =>
        {
            var name = (string)orchestrator!["name"]!;
            Assert.Equal("""["a","b"]""", orchestrator["open"]!.ToJsonString());
            Assert.Equal(
                [WorktreeAddress.Nested(name, "b").Name, WorktreeAddress.Nested(name, "a").Name],
                orchestrator["worktreesWithoutAgent"]!.AsArray().Select(worktree => (string?)worktree!["name"]));
        });
        Assert.Equal(listed.Count, listed.Handed);
    }

    /// <summary>
    /// list-orchestrator lists every orchestrator it can read beside those it cannot - a run whose step log is of an older
    /// shape, a record that does not read - each named with why and the way on, in lines and in the document's
    /// <c>unreadable</c>, and ends in the code they do; a listing of such a run by its name is refused with that why. Red
    /// where the first that does not read ends the listing (OrchestratorService.ListAsync).
    /// </summary>
    [Fact]
    public async Task TheListing_NamesARunThatDoesNotRead_BesideEveryOneThatDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var service = kit.Harness.OrchestratorService;

        foreach (var name in new[] { "o0", "o2", "o3" })
        {
            var created = await service.CreateAsync(kit.Main, name, "model-a", null, session: null, Token);
            Assert.True(created.Succeeded, OrchestrationKit.Describe(created));
        }

        var older = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o0");
        kit.Harness.OrchestrationStore.WriteFlow(older, new FlowFile(2, "o0", "flow", "digest", new Dictionary<string, string>(), "Done", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch));
        var log = File.ReadAllText(older.StepsFile);
        var shape = $"\"schema\":{FlowStepsLog.Schema}";
        Assert.Contains(shape, log, StringComparison.Ordinal);
        File.WriteAllText(older.StepsFile, log.Replace(shape, $"\"schema\":{FlowStepsLog.Schema - 1}", StringComparison.Ordinal));
        var broken = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o2");
        File.WriteAllText(broken.RecordFile, "not a record");

        var byName = await Assert.ThrowsAsync<HarnessException>(() => service.ListAsync(kit.Main, "o0", steps: false, questions: false, json: false, Token));
        var lines = await service.ListAsync(kit.Main, null, steps: false, questions: false, json: false, Token);
        var json = await service.ListAsync(kit.Main, null, steps: false, questions: false, json: true, Token);

        Assert.Equal(HarnessExit.Refused, byName.ExitCode);
        const string Summary = "2 orchestrator(s); 2 orchestrator(s) could not be read: 'o2', 'o0'";
        Assert.Equal((HarnessExit.Refused, Summary), (lines.ExitCode, lines.Message));
        Assert.Equal((HarnessExit.Refused, Summary), (json.ExitCode, json.Message));
        Assert.Equal(["o1", "o3"], lines.Details!.Where(line => line.Contains("  model ", StringComparison.Ordinal)).Select(line => line.Split(' ')[0]));
        var next = $"put right what it names, or {OrchestrationReports.Line(OrchestratorService.DeleteCommand, "o0")} deletes it";
        Assert.Equal($"o0  unreadable: {byName.Message} Next: {next}", lines.Details![^1]);

        var document = JsonNode.Parse(Assert.Single(json.Data))!;
        Assert.Equal(["o1", "o3"], document["orchestrators"]!.AsArray().Select(one => (string?)one!["name"]));
        var unread = document["unreadable"]!.AsArray();
        Assert.Equal(["o2", "o0"], unread.Select(one => (string?)one!["name"]));
        Assert.Contains($"'{broken.RecordFile}'", (string?)unread[0]!["why"], StringComparison.Ordinal);
        Assert.Equal((older.Directory, byName.Message, next, HarnessExit.Refused), ((string?)unread[1]!["directory"], (string?)unread[1]!["why"], (string?)unread[1]!["next"], (int)unread[1]!["exitCode"]!));
    }

    /// <summary>
    /// What a listing offers for a run it could not read: its deletion only where what its records hold does not read and no
    /// engine holds it; a record this process could not read just now - another program's hold of it - is looked at again, and
    /// one a live engine holds is put right, never deleted. Red where every run that did not read is offered its deletion
    /// (ListedUnread.WayOn, FlowRunOwner.MayBeLive).
    /// </summary>
    /// <param name="how">What keeps the run's state from being read.</param>
    [Theory]
    [InlineData("its content")]
    [InlineData("its content, an engine live")]
    [InlineData("its content, its owner unread")]
    [InlineData("another program's hold")]
    [InlineData("another program's hold, an engine live")]
    public async Task ARunThatCouldNotBeReadJustNow_OrAnEngineHolds_IsNeverOfferedItsDeletion(string how)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var harness = kit.Harness;
        var layout = kit.Layout;
        harness.OrchestrationStore.WriteFlow(layout, new FlowFile(2, "o1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch));
        var hold = how.StartsWith("another", StringComparison.Ordinal);

        if (!hold)
        {
            File.WriteAllText(layout.FlowFile, "not a state");
        }

        if (how.EndsWith("an engine live", StringComparison.Ordinal))
        {
            DssHarness.Core.FileSystem.JsonStateFile.Write(harness.FileSystem, layout.OwnerFile, new RunOwner(harness.Identity.CurrentMachine, harness.Identity.CurrentId, DateTimeOffset.UtcNow, harness.Identity.Current), Token);
        }
        else if (how.EndsWith("its owner unread", StringComparison.Ordinal))
        {
            File.WriteAllText(layout.OwnerFile, "not an owner");
        }

        DssHarness.Core.FileSystem.IFileSystem files = hold ? new UnreadableRecord(harness.FileSystem, layout.FlowFile) : harness.FileSystem;
        var service = new OrchestratorService(harness.ContextLoader, harness.GitClient, files, harness.Platform, harness.Output, harness.WorktreeService, harness.HostCopies, new OrchestrationStore(files, harness.Output), harness.OrchestrationLog, harness.ChildSessions, harness.Identity, TimeProvider.System);

        var listed = await service.ListAsync(kit.Main, null, steps: false, questions: false, json: true, Token);

        var unread = Assert.Single(JsonNode.Parse(Assert.Single(listed.Data))!["unreadable"]!.AsArray())!;
        var again = OrchestrationReports.Line(OrchestratorService.ListCommand, "o1");
        Assert.Equal(hold ? HarnessExit.FileFailed : HarnessExit.Refused, listed.ExitCode);
        Assert.Equal(
            hold ? $"it could not be read just now, as while another program holds it: {again} looks at it again"
                : how == "its content" ? $"put right what it names, or {OrchestrationReports.Line(OrchestratorService.DeleteCommand, "o1")} deletes it"
                : $"put right what it names, then {again} looks at it again",
            (string?)unread["next"]);
    }

    /// <summary>
    /// list-orchestrator's JSON names each orchestrator and each agent with where it stands and where its records are, the
    /// directory the bytes of what it shares are kept in among them.
    /// </summary>
    [Fact]
    public async Task TheListing_NamesEachAgentAndWhereItStands()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag", session: "sess-1");

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, name: null, false, false, json: true, Token);

        Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));

        var document = JsonNode.Parse(Assert.Single(listed.Data))!;
        var orchestrator = Assert.Single(document["orchestrators"]!.AsArray())!;
        var agent = Assert.Single(orchestrator["agents"]!.AsArray())!;

        Assert.Equal("o1", (string?)orchestrator["name"]);
        Assert.Equal(4, (int?)orchestrator["parallel"]);
        Assert.Equal("ag", (string?)agent["name"]);
        Assert.Equal(AgentStates.Live, (string?)agent["state"]);
        Assert.Equal("o1/ag", (string?)agent["worktree"]);
        Assert.True((bool?)agent["worktreeExists"]);
        Assert.Equal("sess-1", (string?)agent["session"]);
        Assert.Equal(kit.Layout.AgentRecordFile("ag"), (string?)agent["record"]);
        Assert.Equal(kit.Layout.SeedFile("ag"), (string?)agent["seed"]);
        Assert.Equal(kit.Layout.SharedDirectory("ag"), (string?)agent["shared"]);
    }

    /// <summary>
    /// An orchestrator whose removal stops part way keeps its record, removed last, so it is still there to delete again
    /// rather than leftovers nothing names; run again, the deletion finishes.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorWhoseRemovalStopsPartWay_KeepsItsRecord_AndIsDeletedWhenRunAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Layout.LogsDirectory);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.True(File.Exists(kit.Layout.RecordFile));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// An orchestrator whose folder is emptied, its record last, and cannot be removed says it stands empty, holding no record,
    /// and what removes it; run again, the deletion takes the empty folder for what it is and removes it - never "no
    /// orchestrator named" over a folder left behind.
    /// </summary>
    [Fact]
    public async Task AnOrchestratorWhoseEmptiedFolderCannotBeRemoved_SaysItStandsEmpty_AndIsRemovedWhenRunAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Layout.Directory);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Incomplete, $"Orchestrator 'o1' is not deleted yet: The process cannot access the file '{kit.Layout.Directory}' because it is being used by another process. Its folder '{kit.Layout.Directory}' stands empty, holding no record, so 'dssharness delete-orchestrator o1' run again removes it."),
            (stopped.ExitCode, stopped.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(kit.Layout.Directory));

        // Run again while the folder still cannot be removed, the deletion says so in the same words and code, never raised.
        var again = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((stopped.ExitCode, stopped.Message), (again.ExitCode, again.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(kit.Layout.Directory));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, which stood empty: what a deletion that could not remove it left, no orchestrator and no run"),
            (deleted.ExitCode, deleted.Message, deleted.Details![0]));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A deletion cut off at the orchestrator's record - removed last but the mark beside it (agent.json.deleting), as a crash part
    /// way leaves it - leaves an
    /// orchestrator that reads as gone, being deleted, to every command: a listing passes it over, a listing of it by name and
    /// create-orchestrator by its name are refused (13) as being deleted, nothing written. Run again, the deletion finishes it
    /// with nothing asked again - not --delete-evidence, which the deletion that began was given, kept with its mark - and its
    /// facts say the evidence went, as that deletion decided. Red where the mark does not keep it, or the finish says the
    /// flag it was given (OrchestratorService.DeleteAsync's finish of a marked record). Red where the deletion puts
    /// down no mark before it removes the orchestrator (OrchestratorService.Removed through OrchestrationStore.MarkDeleting),
    /// where the one owner of an orchestrator gone does not read the mark (OrchestrationStore.Gone), or where the deletion run
    /// again asks its refusals over what the first one removed (OrchestratorService.DeleteAsync's finish of a marked record).
    /// </summary>
    [Fact]
    public async Task ADeletionCutOffAtItsRecord_LeavesTheOrchestratorBeingDeleted_AndRunAgainFinishesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("ag"), "k1/notes.md", "kept\n");
        var held = new UndeletableFile(kit.Harness.FileSystem, kit.Layout.RecordFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, held, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(held, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        var record = File.ReadAllText(kit.Layout.RecordFile);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.Incomplete, $"Orchestrator 'o1' is not deleted yet: Access to the path is denied. Its record is kept, so 'dssharness delete-orchestrator o1 --delete-evidence' run again finishes it."),
            (stopped.ExitCode, stopped.Message));
        Assert.Equal([kit.Layout.RecordFile, kit.Layout.DeletionMarkFile], Directory.EnumerateFileSystemEntries(kit.Layout.Directory).Order(StringComparer.Ordinal));
        Assert.Equal(OrchestrationReports.BeingDeleted("o1"), kit.Harness.OrchestrationStore.Gone(kit.Layout));

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, null, steps: false, questions: false, json: false, Token);
        var named = await kit.Harness.OrchestratorService.ListAsync(kit.Main, "o1", steps: false, questions: false, json: false, Token);
        var created = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o1", "opus", parallel: 3, session: null, Token);
        var marked = File.ReadAllText(kit.Layout.RecordFile);

        Assert.Equal((HarnessExit.Success, "no orchestrators"), (listed.ExitCode, listed.Message));
        Assert.Equal((HarnessExit.Refused, OrchestrationReports.BeingDeleted("o1")), (named.ExitCode, named.Message));
        Assert.Equal((HarnessExit.Refused, $"{OrchestrationReports.BeingDeleted("o1")} Nothing was changed."), (created.ExitCode, created.Message));
        Assert.Equal(record, marked);
        var mark = JsonNode.Parse(File.ReadAllText(kit.Layout.DeletionMarkFile))!.AsObject();
        string[] members = [.. mark.Select(member => member.Key)];
        Assert.Equal(["kind", "name", "recordCreatedAt", "evidence"], members);
        Assert.Equal(
            ("orchestrator-deletion", "o1", (string?)JsonNode.Parse(record)!["createdAt"], true),
            ((string?)mark["kind"], (string?)mark["name"], (string?)mark["recordCreatedAt"], (bool?)mark["evidence"]));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, whose deletion had begun and stopped part way"),
            (deleted.ExitCode, deleted.Message, deleted.Details![0]));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: true), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A mark of a deletion begun that does not read is a deletion begun all the same - the run reads as being deleted, said
    /// naming the mark and why - and delete-orchestrator run again finishes it; what the deletion that began decided of the
    /// evidence cannot be told, so this one's own --delete-evidence decides it, under the guard a first deletion keeps:
    /// refused without it while evidence stands, nothing changed, and finished with it, its facts saying the evidence went and
    /// its answer that the mark did not read. Red where the one owner of a run gone takes a mark that does not read for none
    /// (OrchestrationStore.Gone through OrchestrationStore.DeletionMark), where the finish raises over it, or where it deletes
    /// evidence it was not given the flag for (OrchestratorService.DeleteAsync's finish of a marked record).
    /// </summary>
    [Fact]
    public async Task AMarkThatDoesNotRead_IsADeletionBegun_WhoseFinishTakesTheEvidenceAsItsOwnFlagDecides()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("ag"), "k1/notes.md", "kept\n");
        File.WriteAllText(kit.Layout.DeletionMarkFile, "not a mark\n");
        var why = kit.Harness.OrchestrationStore.DeletionMark(kit.Layout, record: null)!.Unread!;

        Assert.StartsWith(
            $"Orchestrator 'o1' is being deleted: the mark of its deletion begun, '{kit.Layout.DeletionMarkFile}', is there and does not read: ",
            kit.Harness.OrchestrationStore.Gone(kit.Layout),
            StringComparison.Ordinal);

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Refused, "Orchestrator 'o1' was not deleted, because it keeps 1 evidence file(s) and 0 transcript file(s) of its agents 'ag'."
                + " Copy out what you need, or pass --delete-evidence to delete them with it. Nothing was changed."
                + $" The mark of a deletion begun beside its record, '{kit.Layout.DeletionMarkFile}', does not read ({why}), so every other command reads the run as being deleted:"
                + " where no deletion of the run began, removing that file reopens the run."),
            (refused.ExitCode, refused.Message));
        Assert.True(File.Exists(Path.Combine(kit.Layout.EvidenceDirectory("ag"), "k1", "notes.md")));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, whose deletion had begun and stopped part way - its mark '{kit.Layout.DeletionMarkFile}' did not read ({why}), so the evidence went as this deletion's --delete-evidence decided"),
            (deleted.ExitCode, deleted.Message, deleted.Details![0]));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: true), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// The finish of a folder a deletion left holding only a mark that does not read says the mark - its file and why - and
    /// that this deletion's own --delete-evidence decided the evidence, as the finish beside a record says it: what the
    /// deletion that began decided cannot be told, so the facts follow this one's flag, never said as that deletion's. Red
    /// where the removal of a folder left empty drops what its mark answered (OrchestratorService.RemoveLeft through
    /// OrchestratorService.MarkUnread).
    /// </summary>
    [Fact]
    public async Task AFolderLeftHoldingAMarkThatDoesNotRead_IsRemovedSayingTheMark_ItsFactsThisDeletionsFlag()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Assert.True((await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token)).Succeeded);
        Directory.CreateDirectory(kit.Layout.Directory);
        File.WriteAllText(kit.Layout.DeletionMarkFile, "{\"kind\": \"other\", \"name\": \"o1\", \"recordCreatedAt\": \"2026-01-01T00:00:00+00:00\"}\n");

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, which stood empty: what a deletion that could not remove it left, no orchestrator and no run"
                + $" - its mark '{kit.Layout.DeletionMarkFile}' did not read (its kind is 'other', not 'orchestrator-deletion'), so this deletion, not given --delete-evidence, found no evidence kept"),
            (deleted.ExitCode, deleted.Message, deleted.Details!.Single()));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: false), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// The finish of a deletion whose mark does not read asks every refusal a first deletion asks: whose the mark is cannot be
    /// told, so a run that stands - here one whose agent still writes - is never removed over it. Refused (13) as a first
    /// deletion is, naming the agent, even given --delete-evidence, nothing changed: the agent's record and tree, the mark as
    /// it was. The way on it names - delete-agent - every other command refuses over the mark as a run being deleted, so the
    /// refusal names the mark, its file and why, and that, where no deletion of the run began, removing that file reopens the
    /// run: followed, delete-agent is not refused, and the deletion then passes. Red where the finish over a mark that does
    /// not read passes the first deletion's refusals by (OrchestratorService.DeleteAsync's finish of a marked record),
    /// removing the open agent's record and leaving its tree; or where its refusal names no way past the mark
    /// (OrchestratorService.MarkUnreadRefusal), a way on refused in turn.
    /// </summary>
    [Fact]
    public async Task TheFinishOverAMarkThatDoesNotRead_AsksWhatAFirstDeletionAsks_NamingAWayOnPastTheMarkThatIsNotRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        File.WriteAllText(kit.Layout.DeletionMarkFile, "not a mark\n");
        var record = File.ReadAllText(Path.Combine(kit.Layout.AgentDirectory("ag"), OrchestratorLayout.RecordFileName));
        var why = kit.Harness.OrchestrationStore.DeletionMark(kit.Layout, record: null)!.Unread!;

        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);
        var agentRefused = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("ag", apply: true, discard: true));

        Assert.Equal(
            (HarnessExit.Refused, $"Orchestrator 'o1' was not deleted: its agent(s) 'ag' are not deleted yet. Delete each with {OrchestrationReports.DeleteAgentLine("o1", "<agent>")}. Nothing was changed."
                + $" The mark of a deletion begun beside its record, '{kit.Layout.DeletionMarkFile}', does not read ({why}), so every other command reads the run as being deleted:"
                + " where no deletion of the run began, removing that file reopens the run."),
            (refused.ExitCode, refused.Message));
        Assert.Equal((HarnessExit.Refused, OrchestrationReports.BeingDeleted(kit.Layout, why)), (agentRefused.ExitCode, agentRefused.Message));
        Assert.Equal(record, File.ReadAllText(Path.Combine(kit.Layout.AgentDirectory("ag"), OrchestratorLayout.RecordFileName)));
        Assert.True(Directory.Exists(kit.Worktree("ag")));
        Assert.Equal("not a mark\n", File.ReadAllText(kit.Layout.DeletionMarkFile));

        File.Delete(kit.Layout.DeletionMarkFile);

        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        Assert.True((await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token)).Succeeded);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// The mark of a deletion begun goes beside the record, never in it: the record a marked run keeps is the very file it was,
    /// in the shape a released build reads strictly - its members those alone - so a released build reads the record of a run
    /// being deleted as the run it was, never as one that does not read, while this build reads the run as being deleted.
    /// Red where the mark is written into the record (OrchestrationStore.MarkDeleting).
    /// </summary>
    [Fact]
    public async Task AMarkedRunsRecord_KeepsTheShapeAReleasedBuildReads_TheMarkBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var record = File.ReadAllText(kit.Layout.RecordFile);

        store.MarkDeleting(kit.Layout, store.ReadOrchestrator(kit.Layout)!, deleteEvidence: true);

        var kept = File.ReadAllText(kit.Layout.RecordFile);
        Assert.Equal(record, kept);
        Assert.Subset(new HashSet<string>(["kind", "name", "model", "createdAt", "parallel", "session"], StringComparer.Ordinal), JsonNode.Parse(kept)!.AsObject().Select(member => member.Key).ToHashSet(StringComparer.Ordinal));
        Assert.True(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.Equal(OrchestrationReports.BeingDeleted(kit.Layout.Name), store.Gone(kit.Layout));
    }

    /// <summary>
    /// A deletion cut off at the mark of its deletion begun - removed after the record, the last of all - leaves a folder
    /// holding nothing but the mark, which stands empty to every reader of its name: said so, and run again the deletion
    /// removes it as one left empty. Red where the mark goes before the record (OrchestratorService.Remove), or where a
    /// folder holding only the mark is not one left empty (OrchestrationStore.LeftEmpty).
    /// </summary>
    [Fact]
    public async Task ADeletionCutOffAtItsMark_LeavesAFolderThatStandsEmpty_AndRunAgainRemovesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var held = new UndeletableFile(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, held, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(held, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Incomplete, $"Orchestrator 'o1' is not deleted yet: Access to the path is denied. Its folder '{kit.Layout.Directory}' stands empty, holding no record, so 'dssharness delete-orchestrator o1' run again removes it."),
            (stopped.ExitCode, stopped.Message));
        Assert.Equal([kit.Layout.DeletionMarkFile], Directory.EnumerateFileSystemEntries(kit.Layout.Directory));
        Assert.True(kit.Harness.OrchestrationStore.LeftEmpty(kit.Layout.Directory));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, which stood empty: what a deletion that could not remove it left, no orchestrator and no run"),
            (deleted.ExitCode, deleted.Message, deleted.Details!.Single()));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A deletion with --delete-evidence cut off at its mark - the evidence gone with everything else, the folder holding
    /// nothing but the mark - is finished by delete-orchestrator run again without the flag, and its facts say the evidence
    /// went, as the deletion that began decided and its mark keeps: the mark there is the one of the deletion being finished,
    /// read with no record to tie it to. Red where the finish of a folder left holding only the mark says the flag it was
    /// given (OrchestratorService.DeleteAsync's removal of a folder left empty).
    /// </summary>
    [Fact]
    public async Task ADeletionWithItsEvidenceCutOffAtItsMark_IsFinishedSayingTheEvidenceWent_AsThatDeletionDecided()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("ag"), "k1/notes.md", "kept\n");
        var held = new UndeletableFile(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, held, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(held, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Equal([kit.Layout.DeletionMarkFile], Directory.EnumerateFileSystemEntries(kit.Layout.Directory));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (deleted.ExitCode, deleted.Message));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: true), deleted.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A mark marks only the record it was put down for: a deletion cut off at its mark leaves a folder holding nothing but
    /// the mark, and a record a released build's create-orchestrator then writes beside it - knowing no mark - is a new
    /// orchestrator that stands: not gone, listed, its agents' commands not refused, and its deletion asks again every
    /// refusal, --delete-evidence among them. Red where the mark is read with no tie to its record
    /// (OrchestrationStore.DeletionMark's RecordCreatedAt), which reads the new orchestrator as being deleted and finishes a
    /// deletion of it nothing asked for. And create-orchestrator by that name removes the mark first, so the folder of the
    /// orchestrator it makes holds no mark: red where it does not (OrchestratorService.CreateAsync through
    /// OrchestrationStore.RemoveLeftMark).
    /// </summary>
    [Fact]
    public async Task AMarkLeftByAnOldDeletion_MarksNoNewRecord_AndCreateOrchestratorRemovesItFirst()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var held = new UndeletableFile(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, held, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(held, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        Assert.Equal(HarnessExit.Incomplete, (await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token)).ExitCode);
        var oldMark = File.ReadAllText(kit.Layout.DeletionMarkFile);

        foreach (var directory in new[] { kit.Layout.LogsDirectory, kit.Layout.WorkRoot, kit.Layout.PlansDirectory("o1"), kit.Layout.AgentsDirectory, kit.Layout.TempDirectory, kit.Layout.ArtifactsDirectory })
        {
            Directory.CreateDirectory(directory);
        }

        store.WriteOrchestrator(kit.Layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "o1", Model = "opus", CreatedAt = DateTimeOffset.UnixEpoch, Parallel = 2 });
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("ag"), "k1/notes.md", "kept\n");

        Assert.Null(store.Gone(kit.Layout));
        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, null, steps: false, questions: false, json: false, Token);
        Assert.Equal((HarnessExit.Success, "1 orchestrator(s)"), (listed.ExitCode, listed.Message));
        var refused = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);
        Assert.Equal(
            (HarnessExit.Refused, "Orchestrator 'o1' was not deleted, because it keeps 1 evidence file(s) and 0 transcript file(s) of its agents 'ag'."
                + " Copy out what you need, or pass --delete-evidence to delete them with it. Nothing was changed."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(oldMark, File.ReadAllText(kit.Layout.DeletionMarkFile));

        Assert.True((await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token)).Succeeded);
        Directory.CreateDirectory(kit.Layout.Directory);
        File.WriteAllText(kit.Layout.DeletionMarkFile, oldMark);

        var created = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o1", "opus", parallel: 3, session: null, Token);

        Assert.Equal((HarnessExit.Success, "created orchestrator 'o1'"), (created.ExitCode, created.Message));
        Assert.False(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.Null(store.Gone(kit.Layout));
    }

    /// <summary>
    /// A deletion whose mark cannot be written - a full disk - ends part way before anything goes: the stop said in its own
    /// code (21) with the line that finishes it, nothing removed - the reading agent's tree and the evidence there - and the
    /// run standing, its record as it was and no mark beside it. Red where a mark that could not be written is passed over,
    /// the removal going on unmarked, or raised as the bare failure (OrchestratorService.Removed's catch of
    /// OrchestrationStore.MarkDeleting).
    /// </summary>
    [Fact]
    public async Task ADeletionWhoseMarkCannotBeWritten_EndsPartWay_NothingRemoved_TheRunStanding()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("rd"), "k1/notes.md", "kept\n");
        var record = File.ReadAllText(kit.Layout.RecordFile);
        var unmarked = new UnwritableMark(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, unmarked, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(unmarked, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(
            (HarnessExit.Incomplete, $"Orchestrator 'o1' is not deleted yet: {UnwritableMark.Why} Its record is kept, so 'dssharness delete-orchestrator o1 --delete-evidence' run again finishes it."),
            (stopped.ExitCode, stopped.Message));
        Assert.True(Directory.Exists(kit.Worktree("rd")));
        Assert.True(File.Exists(Path.Combine(kit.Layout.EvidenceDirectory("rd"), "k1", "notes.md")));
        Assert.False(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.Equal(record, File.ReadAllText(kit.Layout.RecordFile));
        Assert.Null(kit.Harness.OrchestrationStore.Gone(kit.Layout));
    }

    /// <summary>
    /// A mark of a deletion begun this process could not read at all - its look denied - is no deletion told: whether one is
    /// there cannot be told, so the one read of the mark fails as the store's every read of a file it could not read does
    /// (16), naming the mark, and the deletion fails so before anything goes - the reading agent's tree, its evidence and the
    /// record all standing, no mark written. Red where such a mark is taken for a deletion begun (OrchestrationStore.DeletionMark's
    /// read of a mark it could not read), which reads the standing run as being deleted (13) and finishes a deletion of it
    /// nothing asked for.
    /// </summary>
    [Fact]
    public async Task AMarkThatCouldNotBeReadAtAll_IsTheReadsFailure_AndTheDeletionFailsNothingRemoved()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("rd"), "k1/notes.md", "kept\n");
        var record = File.ReadAllText(kit.Layout.RecordFile);
        var unlooked = new UnlookableMark(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile);
        var store = new OrchestrationStore(unlooked, kit.Harness.Output);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, unlooked, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, store, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        var failure = $"'{kit.Layout.DeletionMarkFile}', an orchestrator's deletion mark, could not be read: {UnlookableMark.Why} Nothing was changed.";

        var gone = Assert.Throws<HarnessException>(() => store.Gone(kit.Layout));
        var failed = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token));

        Assert.Equal((HarnessExit.FileFailed, failure), (gone.ExitCode, gone.Message));
        Assert.Equal((HarnessExit.FileFailed, failure), (failed.ExitCode, failed.Message));
        Assert.True(Directory.Exists(kit.Worktree("rd")));
        Assert.True(File.Exists(Path.Combine(kit.Layout.EvidenceDirectory("rd"), "k1", "notes.md")));
        Assert.False(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.Equal(record, File.ReadAllText(kit.Layout.RecordFile));
    }

    /// <summary>
    /// The look at the mark of a deletion begun beside a record that does not read takes only what a look can meet - a
    /// failure of it, a place it could not see past - and words it beside the record's failure: a defect there is no
    /// failure of a look, and passes through as it came, never said as a mark this process could not read. Red where that
    /// look catches every exception (OrchestrationStore.UnreadBesideMark).
    /// </summary>
    [Fact]
    public async Task ADefectAtTheLookAtTheMarkBesideARecordThatDoesNotRead_PassesThrough_NeverSaidAsAnUnreadMark()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = new OrchestrationStore(new DefectAtTheMark(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile), kit.Harness.Output);

        File.WriteAllText(kit.Layout.RecordFile, "{ not a record");

        Assert.Same(DefectAtTheMark.Defect, Assert.Throws<InvalidOperationException>(() => store.ReadOrchestrator(kit.Layout)));
    }

    /// <summary>
    /// Every door of the run asks the one read of the mark, so a mark this process could not read at all keeps each closed
    /// in the read's failure (16), naming the mark - a change of an agent's record, a session's write into the run - nothing
    /// written: never taken for a run being deleted (13), nor for one that stands. Red where the door reads such a mark as a
    /// deletion begun or as none (OrchestrationStore.Gone through OrchestrationStore.DeletionMark).
    /// </summary>
    [Fact]
    public async Task AMarkThatCouldNotBeReadAtAll_KeepsEveryDoorClosed_InTheReadsFailure_NothingWritten()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        var agent = File.ReadAllText(Path.Combine(kit.Layout.AgentDirectory("rd"), OrchestratorLayout.RecordFileName));
        var store = new OrchestrationStore(new UnlookableMark(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile), kit.Harness.Output);
        var failure = $"'{kit.Layout.DeletionMarkFile}', an orchestrator's deletion mark, could not be read: {UnlookableMark.Why} Nothing was changed.";
        var written = false;

        var updated = Assert.Throws<HarnessException>(() => store.UpdateAgent(kit.Layout, "rd", current => current with { State = AgentStates.Deleted }));
        var entered = Assert.Throws<HarnessException>(() => store.IntoTheRun(kit.Layout, () => written = true));

        Assert.Equal((HarnessExit.FileFailed, failure), (updated.ExitCode, updated.Message));
        Assert.Equal((HarnessExit.FileFailed, failure), (entered.ExitCode, entered.Message));
        Assert.False(written);
        Assert.Equal(agent, File.ReadAllText(Path.Combine(kit.Layout.AgentDirectory("rd"), OrchestratorLayout.RecordFileName)));
    }

    /// <summary>
    /// A record that does not read as one, or could not be read at all, stands - but never beside a mark of a deletion begun:
    /// there whether the run stands or is being deleted cannot be told, so the one read of the record fails in the record's
    /// own code (13 where it does not read, 16 where it could not be read at all - never 13 for a record not read at all, and
    /// never said as being deleted), naming the mark and the way on, at every reader of it alike - the one owner of a run
    /// gone, a door (nothing written), create-orchestrator and delete-orchestrator (nothing removed: the record, the mark,
    /// the reading agent's tree and its evidence all as they were) - and a held read, list-orchestrator's, says it once, though
    /// its look at the run meets the very failure its read raised. And the way on is not refused in turn: the record mended,
    /// or read once this process may, delete-orchestrator reads the run by its mark and finishes the deletion it began. Red
    /// where such a record is read as a run being deleted (OrchestrationStore.Gone's catch of the record's read), or where a
    /// reader reads it past the mark (OrchestrationStore.ReadOrchestrator through OrchestrationStore.UnreadBesideMark), which
    /// delete-orchestrator then refuses as a record never guessed at, naming no mark; and where the look's failure is said again
    /// beside the read's (KnownCauses.BesideFailure).
    /// </summary>
    /// <param name="asOne">Whether the record is there and does not read as one; false where it could not be read at all.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARecordWhoseReadFails_BesideAMarkOfItsDeletion_IsTheRecordsOwnFailure_NamingTheMarkAndAWayOnNotRefused(bool asOne)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("rd");
        OrchestrationKit.Write(kit.Layout.EvidenceDirectory("rd"), "k1/notes.md", "kept\n");
        var real = kit.Harness.OrchestrationStore;
        real.MarkDeleting(kit.Layout, real.ReadOrchestrator(kit.Layout)!, deleteEvidence: true);
        var record = File.ReadAllText(kit.Layout.RecordFile);
        var mark = File.ReadAllText(kit.Layout.DeletionMarkFile);
        DssHarness.Core.FileSystem.IFileSystem files = asOne ? kit.Harness.FileSystem : new UnreadableRecord(kit.Harness.FileSystem, kit.Layout.RecordFile);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, files, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, store, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        var unread = record.Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal);
        Assert.NotEqual(record, unread);

        if (asOne)
        {
            File.WriteAllText(kit.Layout.RecordFile, unread);
        }

        var cause = asOne
            ? $"'{kit.Layout.RecordFile}' is {OrchestrationStore.OrchestratorRecordKind}, and does not read as one: its kind is 'other', not 'orchestrator'."
            : $"'{kit.Layout.RecordFile}', {OrchestrationStore.OrchestratorRecordKind}, could not be read: {UnreadableRecord.Why}";
        var failure = (asOne ? HarnessExit.Refused : HarnessExit.FileFailed, BesideTheMark(kit.Layout, cause, asOne));
        var before = Listed(kit.Layout.Directory);
        var written = false;

        var gone = Assert.Throws<HarnessException>(() => store.Gone(kit.Layout));
        var entered = Assert.Throws<HarnessException>(() => store.IntoTheRun(kit.Layout, () => written = true));
        var created = await Assert.ThrowsAsync<HarnessException>(() => service.CreateAsync(kit.Main, "o1", "opus", parallel: 3, session: null, Token));
        var deleted = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token));
        var listed = await UnreadAsync(service, kit.Main);

        Assert.Equal(failure, (gone.ExitCode, gone.Message));
        // A held read whose look at the run meets the very failure its read raised says it once.
        Assert.Equal(failure, listed);
        Assert.Equal(failure, (entered.ExitCode, entered.Message));
        Assert.Equal(failure, (created.ExitCode, created.Message));
        Assert.Equal(failure, (deleted.ExitCode, deleted.Message));
        Assert.False(written);
        Assert.Equal(before, Listed(kit.Layout.Directory));
        Assert.Equal(mark, File.ReadAllText(kit.Layout.DeletionMarkFile));
        Assert.True(Directory.Exists(kit.Worktree("rd")));

        // The way on: the record mended, or read by a process that may read it - the deletion the mark began finished.
        File.WriteAllText(kit.Layout.RecordFile, record);

        var finished = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (finished.ExitCode, finished.Message));
        Assert.Equal(new OrchestratorDeleted("o1", EvidenceDeleted: true), finished.Facts);
        Assert.False(Directory.Exists(kit.Layout.Directory));
        Assert.False(Directory.Exists(kit.Worktree("rd")));

        static string[] Listed(string directory)
            => [.. Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A deletion cut off with its record left beside its mark and nothing else - the record then not reading - is said as the
    /// record's own failure beside the mark (13), and the other way on it names is not refused in turn: the record removed, the
    /// folder holds nothing but the mark, and delete-orchestrator removes it as a folder a deletion left. Red where the
    /// record's failure names a way on that is refused (OrchestrationReports.RecordUnreadBesideMark), or where such a folder
    /// is not taken for one left empty (OrchestrationStore.LeftEmpty).
    /// </summary>
    [Fact]
    public async Task ARecordLeftAloneBesideItsMark_ThatDoesNotRead_IsRemoved_AndTheDeletionFinishesTheFolder()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var held = new UndeletableFile(kit.Harness.FileSystem, kit.Layout.RecordFile);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, held, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, new OrchestrationStore(held, kit.Harness.Output), kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        var record = File.ReadAllText(kit.Layout.RecordFile);
        Assert.Equal(HarnessExit.Incomplete, (await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token)).ExitCode);
        Assert.Equal([kit.Layout.RecordFile, kit.Layout.DeletionMarkFile], Directory.EnumerateFileSystemEntries(kit.Layout.Directory).Order(StringComparer.Ordinal));
        File.WriteAllText(kit.Layout.RecordFile, record.Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token));

        Assert.Equal(
            (HarnessExit.Refused, BesideTheMark(kit.Layout, $"'{kit.Layout.RecordFile}' is {OrchestrationStore.OrchestratorRecordKind}, and does not read as one: its kind is 'other', not 'orchestrator'.", asOne: true)),
            (refused.ExitCode, refused.Message));

        File.Delete(kit.Layout.RecordFile);

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal(
            (HarnessExit.Success, "deleted orchestrator 'o1'", $"removed {kit.Layout.Directory}, which stood empty: what a deletion that could not remove it left, no orchestrator and no run"),
            (deleted.ExitCode, deleted.Message, deleted.Details!.Single()));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A record that does not read as one beside a mark of its deletion begun that does not read either: whether the run
    /// stands or is being deleted cannot be told, so every reader of it - the one owner of a run gone, a door (nothing
    /// written), create-orchestrator, delete-orchestrator and a listing of every run - fails in the record's own code (13),
    /// naming the mark and why it does not read, and the way on; never read past the mark, nor as being deleted. And the way
    /// on is not refused in turn: the record mended, delete-orchestrator finishes the deletion the mark began, asking what a
    /// first deletion asks. Red where the mark's why is dropped from the record's failure
    /// (OrchestrationStore.UnreadBesideMark), where a mark that does not read lets the record be read past it, or where the
    /// record beside it is read as a run being deleted (OrchestrationStore.GoneOrNone).
    /// </summary>
    [Fact]
    public async Task ARecordThatDoesNotRead_BesideAMarkThatDoesNotReadEither_IsTheRecordsOwnFailure_NamingTheMarkAndWhy()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var service = kit.Harness.OrchestratorService;
        store.MarkDeleting(kit.Layout, store.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        var record = File.ReadAllText(kit.Layout.RecordFile);
        File.WriteAllText(kit.Layout.DeletionMarkFile, "null");
        File.WriteAllText(kit.Layout.RecordFile, record.Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal));
        var unread = File.ReadAllText(kit.Layout.RecordFile);
        var failure = (
            HarnessExit.Refused,
            BesideTheMark(kit.Layout, $"'{kit.Layout.RecordFile}' is {OrchestrationStore.OrchestratorRecordKind}, and does not read as one: its kind is 'other', not 'orchestrator'.", asOne: true, markUnread: "it holds null"));
        var written = false;

        var gone = Assert.Throws<HarnessException>(() => store.Gone(kit.Layout));
        var entered = Assert.Throws<HarnessException>(() => store.IntoTheRun(kit.Layout, () => written = true));
        var created = await Assert.ThrowsAsync<HarnessException>(() => service.CreateAsync(kit.Main, "o1", "model-a", parallel: null, session: null, Token));
        var deleted = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token));
        var listed = await UnreadAsync(service, kit.Main);

        Assert.Equal(
            [failure, failure, failure, failure, failure],
            new[] { gone, entered, created, deleted }.Select(raised => (raised.ExitCode, raised.Message)).Append(listed));
        Assert.False(written);
        Assert.Equal((unread, "null"), (File.ReadAllText(kit.Layout.RecordFile), File.ReadAllText(kit.Layout.DeletionMarkFile)));

        // The way on: the record mended - the deletion the mark began finished, as a first deletion would be.
        File.WriteAllText(kit.Layout.RecordFile, record);

        var finished = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.Equal((HarnessExit.Success, "deleted orchestrator 'o1'"), (finished.ExitCode, finished.Message));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// A record this process could not even look for, beside a mark of its deletion begun that reads, is said as a record it
    /// could not read at all is (16), naming the mark and the way on, by every look at it as by its read - the one owner of a
    /// run gone, a door (nothing written), the owner of a name a run holds, create-orchestrator, delete-orchestrator and a
    /// listing of every run - and a held read whose look meets it says it once. Red where the look at whether the record is
    /// there goes past the mark (OrchestrationStore.RecordKind through OrchestrationStore.BesideItsMark), raised bare as the
    /// look's own failure.
    /// </summary>
    [Fact]
    public async Task ARecordThatCannotBeLookedFor_BesideAMarkThatReads_IsSaidNamingTheMark_ByEveryLookAtIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var real = kit.Harness.OrchestrationStore;
        real.MarkDeleting(kit.Layout, real.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        var record = File.ReadAllText(kit.Layout.RecordFile);
        var mark = File.ReadAllText(kit.Layout.DeletionMarkFile);
        var files = new UnlookableRecord(kit.Harness.FileSystem, kit.Layout.RecordFile);
        var store = new OrchestrationStore(files, kit.Harness.Output);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, files, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, store, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);
        var failure = (HarnessExit.FileFailed, BesideTheMark(kit.Layout, $"'{kit.Layout.RecordFile}', {OrchestrationStore.OrchestratorRecordKind}, could not be read: {UnlookableRecord.Why}", asOne: false));
        var written = false;

        var gone = Assert.Throws<HarnessException>(() => store.Gone(kit.Layout));
        var entered = Assert.Throws<HarnessException>(() => store.IntoTheRun(kit.Layout, () => written = true));
        var taken = Assert.Throws<HarnessException>(() => store.NameTaken(kit.Layout));
        var held = Assert.Throws<HarnessException>(() => store.OfTheRun(kit.Layout, () => store.ReadStanding(kit.Layout)));
        var created = await Assert.ThrowsAsync<HarnessException>(() => service.CreateAsync(kit.Main, "o1", "model-a", parallel: null, session: null, Token));
        var deleted = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token));
        var listed = await UnreadAsync(service, kit.Main);

        Assert.Equal(
            [failure, failure, failure, failure, failure, failure, failure],
            new[] { gone, entered, taken, held, created, deleted }.Select(raised => (raised.ExitCode, raised.Message)).Append(listed));
        Assert.False(written);
        Assert.Equal((record, mark), (File.ReadAllText(kit.Layout.RecordFile), File.ReadAllText(kit.Layout.DeletionMarkFile)));
    }

    /// <summary>The code and the why a listing of every run says the one run it could not read by, the listing ending in that code.</summary>
    private static async Task<(int Code, string Why)> UnreadAsync(IOrchestratorService service, string main)
    {
        var listed = await service.ListAsync(main, null, steps: false, questions: false, json: true, Token);
        var unread = Assert.Single(JsonNode.Parse(Assert.Single(listed.Data))!["unreadable"]!.AsArray())!;
        Assert.Equal((int)unread["exitCode"]!, listed.ExitCode);
        return (listed.ExitCode, (string)unread["why"]!);
    }

    /// <summary>A file system on which whether a run's record is there cannot be looked at: access denied.</summary>
    private sealed class UnlookableRecord(DssHarness.Core.FileSystem.IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        /// <summary>What a look at the record raises.</summary>
        public const string Why = "Access to the path is denied.";

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.OrdinalIgnoreCase) ? throw new UnauthorizedAccessException(Why) : base.KindOf(path);
    }

    /// <summary>
    /// A record that does not read beside a mark this process could not read at all: whether a mark is there cannot be told,
    /// so the record's own failure (13) is raised with the mark's (16) beside it, neither hiding the other, nothing written -
    /// the record's naming the way on that works there: this process let read the mark, then the record mended. Red where
    /// the look at the mark's failure stands in for the record's (OrchestrationStore.UnreadBesideMark's catch), or where the
    /// record's failure names no way on past the mark (OrchestrationReports.RecordUnreadBesideMark).
    /// </summary>
    [Fact]
    public async Task ARecordThatDoesNotRead_BesideAMarkThatCouldNotBeReadAtAll_IsRaisedWithTheMarksFailureBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var real = kit.Harness.OrchestrationStore;
        real.MarkDeleting(kit.Layout, real.ReadOrchestrator(kit.Layout)!, deleteEvidence: false);
        File.WriteAllText(kit.Layout.RecordFile, File.ReadAllText(kit.Layout.RecordFile).Replace("\"kind\": \"orchestrator\"", "\"kind\": \"other\"", StringComparison.Ordinal));
        var store = new OrchestrationStore(new UnlookableMark(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile), kit.Harness.Output);
        var written = false;

        var entered = Assert.Throws<HarnessException>(() => store.IntoTheRun(kit.Layout, () => written = true));

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Then(
                BesideTheMark(kit.Layout, $"'{kit.Layout.RecordFile}' is {OrchestrationStore.OrchestratorRecordKind}, and does not read as one: its kind is 'other', not 'orchestrator'.", asOne: true, markUnseen: true),
                $"'{kit.Layout.DeletionMarkFile}', an orchestrator's deletion mark, could not be read: {UnlookableMark.Why} Nothing was changed.")),
            (entered.ExitCode, entered.Message));
        Assert.False(written);
    }

    /// <summary>
    /// What every reader of a run's record whose read failed beside the mark of a deletion begun is told, whole: the record's
    /// own failure, the mark, and the way on.
    /// </summary>
    /// <param name="layout">The run.</param>
    /// <param name="cause">The record's own failure, as its read says it.</param>
    /// <param name="asOne">Whether the record does not read as one; false where it could not be read at all.</param>
    /// <param name="markUnread">Why the mark does not read as one either, as its read says it; null where it reads.</param>
    /// <param name="markUnseen">Whether this process could not read the mark at all.</param>
    internal static string BesideTheMark(OrchestratorLayout layout, string cause, bool asOne, string? markUnread = null, bool markUnseen = false)
        => $"{cause} "
            + (markUnseen
                ? $"Whether the mark of a deletion begun is down beside it, '{layout.DeletionMarkFile}', cannot be told: this process could not read it."
                : $"The mark of a deletion begun is down beside it, '{layout.DeletionMarkFile}'" + (markUnread is { } mark ? $", and it does not read either: {mark}." : "."))
            + " Whether the run stands or is being deleted cannot be told "
            + $"until its {(markUnseen ? "mark and its record read" : "record reads")}, so nothing reads or writes it as either: "
            + (markUnseen ? "let this process read the mark, then " : string.Empty)
            + (asOne ? "mend the record so it reads" : "let this process read the record")
            + $", and 'dssharness delete-orchestrator {layout.Name}' reads the run by its mark and finishes a deletion the mark began for it; or, where its "
            + $"folder holds nothing but the record and the mark, remove the record, and 'dssharness delete-orchestrator {layout.Name}' removes the folder a "
            + "deletion left holding only the mark. Nothing was changed.";

    /// <summary>
    /// A deletion begun holds exactly one of its two answers, made only by its two makers: a mark that reads, or why one
    /// there does not read as one. A mark this process could not read at all is none of them: the one read of the mark goes
    /// through the store's read of a record or why it does not read, which fails it (16, naming the mark) - its bytes held by
    /// another process as its look - so no deletion begun is made of it. Red where the read of the mark takes a mark it could
    /// not read for one there that does not read (OrchestrationStore.DeletionMark), which reads the run as being deleted.
    /// </summary>
    [Fact]
    public async Task ADeletionBegun_IsAMarkThatReads_OrWhyOneThereDoesNotRead_NeverOneThatCouldNotBeRead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!;
        File.WriteAllText(kit.Layout.DeletionMarkFile, "null");
        var unread = kit.Harness.OrchestrationStore.DeletionMark(kit.Layout, record)!;
        var store = new OrchestrationStore(new Held(kit.Harness.FileSystem, kit.Layout.DeletionMarkFile), kit.Harness.Output);

        var failed = Assert.Throws<HarnessException>(() => store.DeletionMark(kit.Layout, record));

        Assert.Equal((null, "it holds null"), (unread.Mark, unread.Unread));
        Assert.Equal(
            (HarnessExit.FileFailed, $"'{kit.Layout.DeletionMarkFile}', {OrchestrationStore.DeletionMarkKind}, could not be read: {Held.Why}. Nothing was changed."),
            (failed.ExitCode, failed.Message));
    }

    /// <summary>
    /// The removal of a mark an old deletion left takes its caller's word that no record stands - a start's folder found
    /// standing empty, create-orchestrator's record read as none, each under its own hold - and looks at the record no
    /// second time: the mark there goes. Red where it decides again whether a record stands
    /// (OrchestrationStore.RemoveLeftMark), a second look at the record each start and each create makes.
    /// </summary>
    [Fact]
    public async Task TheRemovalOfALeftMark_TakesItsCallersWord_TheRecordNotLookedAtAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        File.WriteAllText(kit.Layout.DeletionMarkFile, "not a mark\n");

        kit.Harness.OrchestrationStore.RemoveLeftMark(kit.Layout);

        Assert.False(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.True(File.Exists(kit.Layout.RecordFile));
    }

    /// <summary>
    /// The one owner of a run gone, handed the record its caller read (OrchestrationStore.ReadStanding), reads and looks at
    /// that record no second time - only the mark beside it is asked - so a listing reads each run's record once and looks at
    /// it once, and a run whose deletion began is gone all the same. Red where Gone reads or looks at the record again
    /// (OrchestrationStore.GoneAsRead).
    /// </summary>
    [Fact]
    public async Task GoneOverARecordRead_ReadsAndLooksAtItNoSecondTime()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var counted = new CountedRecord(kit.Harness.FileSystem, kit.Layout.RecordFile);
        var store = new OrchestrationStore(counted, kit.Harness.Output);
        var read = store.ReadStanding(kit.Layout)!;
        var before = counted.Asked;

        Assert.True(before > 0, "the read of the record is counted");
        Assert.Null(store.GoneAsRead(kit.Layout, read.Record));
        Assert.Equal(before, counted.Asked);

        store.MarkDeleting(kit.Layout, read.Record, deleteEvidence: false);
        var marked = counted.Asked;

        Assert.Equal(OrchestrationReports.BeingDeleted("o1"), store.GoneAsRead(kit.Layout, read.Record));
        Assert.Equal(marked, counted.Asked);
    }

    /// <summary>A file system that counts every read of a run's record and every look at it.</summary>
    internal sealed class CountedRecord(DssHarness.Core.FileSystem.IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the record was read or looked at.</summary>
        public int Asked { get; private set; }

        public override bool FileExists(string path) => Counted(path, () => base.FileExists(path));

        public override DssHarness.Core.FileSystem.FileStanding? StandingOf(string path) => Counted(path, () => base.StandingOf(path));

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path) => Counted(path, () => base.KindOf(path));

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path, bool linkKind) => Counted(path, () => base.KindOf(path, linkKind));

        public override Stream OpenRead(string path) => Counted(path, () => base.OpenRead(path));

        private T Counted<T>(string path, Func<T> asked)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.OrdinalIgnoreCase))
            {
                Asked++;
            }

            return asked();
        }
    }

    /// <summary>A file system on which whether the mark of a deletion begun is there cannot be looked at: access denied.</summary>
    private sealed class UnlookableMark(DssHarness.Core.FileSystem.IFileSystem inner, string mark) : PassThroughFileSystem(inner)
    {
        /// <summary>What a look at the mark raises.</summary>
        public const string Why = "Access to the path is denied.";

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(mark), StringComparison.OrdinalIgnoreCase) ? throw new UnauthorizedAccessException(Why) : base.KindOf(path);
    }

    /// <summary>A file system on which a look at the mark of a deletion begun meets a defect.</summary>
    private sealed class DefectAtTheMark(DssHarness.Core.FileSystem.IFileSystem inner, string mark) : PassThroughFileSystem(inner)
    {
        /// <summary>What a look at the mark raises.</summary>
        public static readonly InvalidOperationException Defect = new("a defect at the mark's look");

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(mark), StringComparison.OrdinalIgnoreCase) ? throw Defect : base.KindOf(path);
    }

    /// <summary>A file system on which a run's record is there and this process may not read it: access denied.</summary>
    private sealed class UnreadableRecord(DssHarness.Core.FileSystem.IFileSystem inner, string record) : PassThroughFileSystem(inner)
    {
        /// <summary>What a read of the record raises.</summary>
        public const string Why = "Access to the path is denied.";

        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.OrdinalIgnoreCase) ? throw new UnauthorizedAccessException(Why) : base.OpenRead(path);
    }

    /// <summary>A file system on which the mark of a deletion begun cannot be written: a full disk.</summary>
    internal sealed class UnwritableMark(DssHarness.Core.FileSystem.IFileSystem inner, string mark) : PassThroughFileSystem(inner)
    {
        /// <summary>What a write of the mark raises.</summary>
        public const string Why = "There is not enough space on the disk.";

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, mark, StringComparison.Ordinal))
            {
                throw new IOException(Why);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// An agent's folder a removal emptied, its record last, and could not take is no agent: the orchestrator's deletion run
    /// again passes over it and finishes, rather than being refused over what nothing names.
    /// </summary>
    [Fact]
    public async Task AnAgentsEmptiedFolderARemovalCouldNotTake_IsPassedOver_AndTheDeletionFinishesWhenRunAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Layout.AgentDirectory("ag"));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Empty(Directory.EnumerateFileSystemEntries(kit.Layout.AgentDirectory("ag")));
        Assert.Empty(kit.Harness.OrchestrationStore.Agents(kit.Layout));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>A list of worktrees git cannot give is never read as no worktree below the orchestrator's directory.</summary>
    [Fact]
    public async Task DeletingAnOrchestrator_WhenGitCannotListItsWorktrees_IsNeverReadAsNoneBelow()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Worktrees);
        var git = new InterceptingGitClient(kit.Harness.GitClient) { ListWorktreesFailure = DssHarness.Core.Git.GitFailure.Of("Could not list the worktrees: broken.") };
        var service = new OrchestratorService(kit.Harness.ContextLoader, git, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var failure = await Assert.ThrowsAsync<HarnessException>(() => service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token));

        Assert.Equal(HarnessExit.FileFailed, failure.ExitCode);
        Assert.True(File.Exists(kit.Layout.RecordFile));
    }

    /// <summary>The real file system, except that one directory cannot be deleted, as while a program holds a file in it.</summary>
    private sealed class StuckDirectoryFileSystem(Core.FileSystem.IFileSystem inner, string stuck) : PassThroughFileSystem(inner)
    {
        public override void DeleteDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(stuck), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// A removal stopped inside an agent's directory by a place the walk cannot see past ends 13 naming the place - never as
    /// nothing done - with that agent's record kept and the line that finishes the deletion said, as a file failure's stop
    /// is.
    /// </summary>
    [Fact]
    public async Task ARemovalStoppedByAnUntoldPlace_EndsRefusedNamingIt_WithTheLineThatFinishesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.AgentDirectory("ag"), "notes/handoff.md", "done\n");
        var untold = new UntoldOn(kit.Harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.DeleteDirectory), Path.Combine(kit.Layout.AgentDirectory("ag"), "notes"));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, untold, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.StartsWith(
            $"Orchestrator 'o1' is not deleted yet: {KnownCauses.Refusal(Assert.Single(untold.Raised)).Message} Its record is kept, so ",
            stopped.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(" --delete-evidence' run again finishes it.", stopped.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(kit.Layout.AgentRecordFile("ag")));
        Assert.True(File.Exists(kit.Layout.RecordFile));
    }

    /// <summary>
    /// A removal that stops inside an agent's directory leaves that agent's record, removed after everything else of it,
    /// so the orchestrator's deletion finishes when run again rather than being refused over a directory nothing names.
    /// </summary>
    [Fact]
    public async Task ARemovalStoppedInsideAnAgent_KeepsThatAgentsRecord_AndFinishesWhenRunAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        Assert.True((await kit.DeleteAsync("ag", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.AgentDirectory("ag"), "notes/handoff.md", "done\n");
        var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, Path.Combine(kit.Layout.AgentDirectory("ag"), "notes"));
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var stopped = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.True(File.Exists(kit.Layout.AgentRecordFile("ag")));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, "o1", deleteEvidence: true, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>A directory under the worktrees root that cannot be removed once the orchestrator is gone is said beside the deletion, never in place of it.</summary>
    [Fact]
    public async Task ADirectoryUnderTheRootThatCannotBeRemoved_IsSaid_AndTheOrchestratorIsStillDeleted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Worktrees);
        var stuck = new StuckDirectoryFileSystem(kit.Harness.FileSystem, kit.Worktrees);
        var service = new OrchestratorService(kit.Harness.ContextLoader, kit.Harness.GitClient, stuck, kit.Harness.Platform, kit.Harness.Output, kit.Harness.WorktreeService, kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

        var deleted = await service.DeleteAsync(kit.Main, "o1", deleteEvidence: false, Token);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.Contains(deleted.Details!, line => line.StartsWith($"its directory under the worktrees root, '{kit.Worktrees}', is empty and could not be removed", StringComparison.Ordinal));
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>
    /// list-orchestrator's text names where each agent stands - live, deleted and abandoned, or unreadable - and counts its
    /// open agents as create-agent does: every one not deleted, one whose record does not read among them - and no folder that
    /// holds no record, which it says names no agent, with the command that takes it away.
    /// </summary>
    [Fact]
    public async Task TheListing_SaysWhereEachAgentStands_AndCountsItsOpenAgents()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("live");
        await kit.CreateAgentAsync("gone");
        Assert.True((await kit.DeleteAsync("gone", apply: true, discard: true)).Succeeded);
        OrchestrationKit.Write(kit.Layout.AgentDirectory("odd"), "agent.json", "{");
        OrchestrationKit.Write(kit.Layout.AgentDirectory("left"), "work/notes.txt", "left\n");

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, name: null, false, false, json: false, Token);

        Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));
        Assert.Contains(listed.Details!, line => line.StartsWith("o1  model model-a, 2 of at most 4 agent(s) open", StringComparison.Ordinal));
        Assert.Contains(listed.Details!, line => line.StartsWith("  live  live at ", StringComparison.Ordinal));
        Assert.Contains(listed.Details!, line => line.StartsWith("  gone  deleted at ", StringComparison.Ordinal) && line.Contains(", abandoned", StringComparison.Ordinal));
        Assert.Contains(listed.Details!, line => line.StartsWith("  odd  unreadable: ", StringComparison.Ordinal));
        Assert.Contains($"  left  no agent: '{kit.Layout.AgentRecordFile("left")}' is not there, so its folder names none; {OrchestrationReports.DeleteAgentLine("o1", "left")} takes it away", listed.Details!);
    }

    /// <summary>list-orchestrator names one orchestrator when asked, refuses one that does not exist, and says a live agent's worktree is gone where it is.</summary>
    [Fact]
    public async Task TheListingOfOneOrchestrator_SaysAGoneWorktreeIsGone_AndRefusesAnUnknownOne()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        Assert.True((await kit.Harness.WorktreeService.DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: true, cancellationToken: Token)).Succeeded);

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, "o1", false, false, json: true, Token);
        var unknown = await kit.Harness.OrchestratorService.ListAsync(kit.Main, "nope", false, false, json: true, Token);

        var agent = Assert.Single(Assert.Single(JsonNode.Parse(Assert.Single(listed.Data))!["orchestrators"]!.AsArray())!["agents"]!.AsArray())!;
        Assert.False((bool?)agent["worktreeExists"]);
        Assert.Equal(worktree, (string?)agent["path"]);
        Assert.Equal(HarnessExit.Refused, unknown.ExitCode);
        Assert.StartsWith("No orchestrator named 'nope'.", unknown.Message);
    }

    /// <summary>
    /// A provider's ids are its own, of any length: an orchestrator made on a three-hundred-character model, recording a
    /// three-hundred-character Claude session, keeps both whole; and a conversation whose id is as long is kept in the
    /// directory its id's SHA-256 digest names, which every file system takes, while an id no longer than a digest still
    /// names its own directory, where an earlier release kept it.
    /// </summary>
    [Fact]
    public async Task AThreeHundredCharacterProviderId_IsAccepted()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var model = "accounts/acme/models/" + new string('m', 279);
        var session = new string('s', 300);

        var made = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", model, null, session, Token);

        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        var record = kit.Harness.OrchestrationStore.ReadOrchestrator(OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o2"))!;
        Assert.Equal((300, model, session), (record.Model.Length, record.Model, record.Session));

        var conversation = new string('c', 300);
        var sessions = Path.Combine(temp.Path, OrchestratorLayout.SessionsDirectoryName);
        var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(conversation)));
        var kept = OrchestratorLayout.SessionDirectoryIn(sessions, conversation);

        Assert.True(OrchestratorLayout.IsSessionId(conversation));
        Assert.Equal(Path.Combine(sessions, digest), kept);

        // The directory is one the file system takes, and holds the conversation.
        Directory.CreateDirectory(kept);
        File.WriteAllText(Path.Combine(kept, "conversation.jsonl"), "{}\n");
        Assert.True(File.Exists(Path.Combine(OrchestratorLayout.SessionDirectoryIn(sessions, conversation), "conversation.jsonl")));

        Assert.Equal(Path.Combine(sessions, "conv-1"), OrchestratorLayout.SessionDirectoryIn(sessions, "conv-1"));
        Assert.Equal(Path.Combine(sessions, new string('a', 64)), OrchestratorLayout.SessionDirectoryIn(sessions, new string('a', 64)));
    }

    /// <summary>An orchestrator allowing no agent at all is a usage error.</summary>
    [Fact]
    public async Task AnOrchestratorAllowingNoAgent_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var refused = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", 0, null, Token);

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.False(Directory.Exists(OrchestratorLayout.Of(new Core.Repository.HarnessLayout(kit.Main, kit.Main), "o2").Directory));
    }
}
