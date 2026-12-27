using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// The tree create-agent gives an agent: a repository of its own, which the main checkout's git records nowhere and whose
/// objects and refs never reach the main checkout, kept standing by keepalives in the main checkout - and the linked
/// worktrees an earlier version gave agents, still read, folded, rebased and deleted.
/// </summary>
public sealed class AgentTreesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// create-agent makes the agent's worktree a repository of its own and records it so: its .git is a directory, the
    /// main checkout's git lists no worktree but the main one, the commit it stands on is kept alive in the main
    /// checkout, and list-worktree lists it by its address as a repository.
    /// </summary>
    [Fact]
    public async Task AnAgentsTree_IsARepositoryOfItsOwn_AndMainsWorktreeListHoldsMainAlone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var worktree = await kit.CreateAgentAsync("ag");
        var record = kit.Record("ag");

        Assert.Equal(AgentRecord.TreeRepository, record.Tree);
        Assert.True(Directory.Exists(Path.Combine(worktree, ".git")));
        Assert.Equal(record.Base, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-base/o1/ag", Token));
        Assert.Equal(record.Base, await kit.Harness.GitClient.ResolveCommitAsync(worktree, "HEAD", Token));
        Assert.Equal([true], (await kit.Harness.GitClient.ListWorktreesAsync(kit.Main, Token)).Placed.Select(listed => listed.IsMain));
        Assert.Equal(
            [("o1/ag", WorktreeListing.RepositoryKind)],
            (await kit.Harness.WorktreeService.ListAsync(kit.Main, Token)).Select(listed => (listed.Name, listed.Kind)));
        Assert.Contains("\"tree\": \"repository\"", File.ReadAllText(kit.Layout.AgentRecordFile("ag")), StringComparison.Ordinal);
    }

    /// <summary>
    /// While an agent's base moves, the main checkout keeps both commits alive - the base's keepalive the old one, the
    /// move's the new one - from before anything is written into its worktree; once its record names the new base, the
    /// base's keepalive names it and the move's is gone.
    /// </summary>
    [Fact]
    public async Task ARebase_KeepsBothCommitsAliveUntilItsRecordNamesTheNew()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var from = kit.Record("ag").Base!;
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var to = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var seen = new List<(string? Base, string? Moving, string? Recorded)>();
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            BeforeCheckOut = _ => seen.Add((
                kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-base/o1/ag", Token).GetAwaiter().GetResult(),
                kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-moving/o1/ag", Token).GetAwaiter().GetResult(),
                kit.Record("ag").Base)),
        };

        var applied = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git).RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.NotEmpty(seen);
        Assert.All(seen, moment => Assert.Equal((from, to, from), moment));
        Assert.Equal(to, kit.Record("ag").Base);
        Assert.Equal(to, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-base/o1/ag", Token));
        Assert.Null(await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-moving/o1/ag", Token));
    }

    /// <summary>
    /// A move whose commit cannot be kept alive in the main checkout is refused before anything is recorded or written.
    /// </summary>
    [Fact]
    public async Task AMoveWhoseKeepaliveCannotBeWritten_IsRefused_NothingChanged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var from = kit.Record("ag").Base!;
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var to = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["update-ref", "refs/harness/worktree-moving/o1/ag", ..] ? new Core.Git.GitCommandResult(1, string.Empty, "fatal: cannot lock ref") : null,
        };

        var refused = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git).RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.Equal(HarnessExit.FileFailed, refused.ExitCode);
        Assert.Equal(
            $"The base of agent 'ag' of 'o1' was not moved: the commit it would move to, {OrchestrationReports.Base(to)}, could not be kept alive in the "
            + "main checkout as 'refs/harness/worktree-moving/o1/ag': fatal: cannot lock ref. Nothing was changed.",
            refused.Message);
        Assert.Equal((from, null), (kit.Record("ag").Base, kit.Record("ag").Moving));
        Assert.Equal("two\n", OrchestrationKit.Read(worktree, "b.txt"));
    }

    /// <summary>
    /// A move whose keepalives cannot be settled once its record names the new base still stands, and says how to settle
    /// them by hand.
    /// </summary>
    [Fact]
    public async Task AKeepaliveThatCannotBeSettled_IsSaid_AndTheMoveStands()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\ncommitted\n");
        await kit.Harness.CommitAllAsync(kit.Main, "between waves", Token);
        var to = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["update-ref", "refs/harness/worktree-base/o1/ag", ..] ? new Core.Git.GitCommandResult(1, string.Empty, "fatal: cannot lock ref") : null,
        };

        var applied = await kit.Harness.Agents(kit.Harness.FileSystem, kit.Harness.AnchorRegistryService, git).RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token);

        Assert.True(applied.Succeeded, OrchestrationKit.Describe(applied));
        Assert.Contains(
            "its base is recorded in its record, and the main checkout's keepalives of it could not be settled: fatal: cannot lock ref; "
            + $"'git update-ref refs/harness/worktree-base/o1/ag {to}' and 'git update-ref -d refs/harness/worktree-moving/o1/ag' settle them",
            applied.Details!);
        Assert.Equal(to, kit.Record("ag").Base);

        // The move's keepalive still keeps the new base alive, so the agent stays whole.
        Assert.Equal(to, await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "refs/harness/worktree-moving/o1/ag", Token));
        Assert.True((await kit.FoldAsync("ag", apply: false)).Succeeded);
    }

    /// <summary>
    /// An object the agent stores in its own repository under the id of a base blob - content that does not hash to its
    /// name, which git reads before the borrowed one - never reaches the main checkout: the fold reads the base from the
    /// main checkout's store and the agent's files as files, so the main tree gets the agent's bytes exactly and the main
    /// checkout's store holds only its own objects.
    /// </summary>
    [Fact]
    public async Task AnObjectTheAgentPlantsUnderABaseId_NeverReachesMain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");
        var baseBlob = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", kit.Record("ag").Base + ":b.txt"], Token)).StandardOutput.Trim();

        // A loose object written by hand under the base blob's id, holding other content.
        var planted = Path.Combine(worktree, ".git", "objects", baseBlob[..2], baseBlob[2..]);
        Directory.CreateDirectory(Path.GetDirectoryName(planted)!);
        var content = Encoding.ASCII.GetBytes("planted base\n");

        using (var file = File.Create(planted))
        using (var zlib = new ZLibStream(file, CompressionLevel.Optimal))
        {
            zlib.Write([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]);
        }

        Assert.Equal("planted base\n", (await kit.Harness.RunGitAsync(worktree, ["cat-file", "-p", baseBlob], Token)).StandardOutput);

        OrchestrationKit.Write(worktree, "b.txt", "two\nthe agent's line\n");
        var folded = await kit.FoldAsync("ag", apply: true);

        Assert.True(folded.Succeeded, OrchestrationKit.Describe(folded));
        Assert.Equal(Encoding.UTF8.GetBytes("two\nthe agent's line\n"), File.ReadAllBytes(Path.Combine(kit.Main, "b.txt")));
        Assert.Equal("two\n", (await kit.Harness.RunGitAsync(kit.Main, ["cat-file", "-p", baseBlob], Token)).StandardOutput);
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(kit.Main, ["fsck", "--no-dangling", "--no-progress"], Token)).StandardOutput);
    }

    /// <summary>
    /// An agent whose base nothing keeps alive in the main checkout any more is refused by every verb that works on it,
    /// naming the ref that keeps it and the command that writes it again while the commit is there.
    /// </summary>
    [Fact]
    public async Task AMissingKeepalive_RefusesTheFold_NamingTheRemedy()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var based = kit.Record("ag").Base!;
        await kit.GitAsync(kit.Main, "update-ref", "-d", "refs/harness/worktree-base/o1/ag");

        var refused = await kit.FoldAsync("ag", apply: true);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"Agent 'ag' of 'o1': the main checkout keeps nothing alive at 'refs/harness/worktree-base/o1/ag' for {OrchestrationReports.Base(based)}, the "
            + "commit its repository stands on and borrows from the main checkout's store. Nothing was read, written or removed: "
            + $"'git -C {kit.Main} update-ref refs/harness/worktree-base/o1/ag {based}' keeps it again, while it is there.",
            refused.Message);
    }

    /// <summary>
    /// A record that names a repository of its own while a linked worktree stands at its path is refused as no tree of the
    /// agent's, nothing read: the two are not the same tree.
    /// </summary>
    [Fact]
    public async Task ALinkedWorktreeWhereTheRecordNamesARepository_IsRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag", empty: true);
        kit.Harness.FileSystem.DeleteDirectory(worktree);
        await kit.LinkedWorktreeAsync("ag");

        var refused = await kit.FoldAsync("ag", apply: false);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"Agent 'ag' of 'o1': '{worktree}' is not a worktree of this repository - it is one of git's linked worktrees, and its record says it was made "
            + "a repository of its own. Nothing was read, written or removed.",
            refused.Message);
    }

    /// <summary>
    /// One agent whose worktree's place cannot be told is that agent's problem in list-orchestrator, said in the words its
    /// verbs are refused in, and never the end of the listing: every other agent is listed as it stands. Red where the place
    /// is let through.
    /// </summary>
    [Fact]
    public async Task AnAgentWhosePlaceCannotBeTold_IsSaidAsItsProblem_AndTheRestListed()
    {
        using var temp = new TempDirectory();
        using var outer = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag", empty: true);
        await kit.CreateAgentAsync("ok", empty: true);

        var past = new LinkToUntold(kit.Harness.FileSystem, worktree, outer.Combine("closed"));
        var listed = await ListingOver(kit, past).ListAsync(kit.Main, name: null, false, false, json: false, Token);

        Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));
        Assert.Contains(
            listed.Details ?? [],
            line => line.Trim().StartsWith($"ag  live, and its worktree at '{worktree}' cannot be worked on: {past.Raised(worktree).Message.TrimEnd('.')}", StringComparison.Ordinal));
        Assert.Contains(listed.Details ?? [], line => line.Trim().StartsWith("ok  live at '", StringComparison.Ordinal));
    }

    /// <summary>
    /// An agent a release before v0.6.19 made - its worktree one of git's linked worktrees, its record saying nothing of it -
    /// is refused by name with what to do: a fold, a rebase and a deletion each touch nothing, forced or not, and
    /// list-orchestrator lists it so beside the agents it reads. The history of one deleted since is read as it always was.
    /// Red where the record is read as any other's.
    /// </summary>
    [Fact]
    public async Task AnAgentMadeAsALinkedWorktree_IsRefusedByName_WithItsWorkLeftAsItIs()
    {
        const string why = "a release before v0.6.19 made this agent, its worktree one of git's linked worktrees, and no such agent is worked on: take its work out of it with git, "
            + "remove it by 'git worktree remove', then delete the agent's directory";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("gone", empty: true);
        Assert.True((await kit.DeleteAsync("gone", apply: true, discard: true)).Succeeded);
        var worktree = await kit.CreateAgentAsync("ag", empty: true);
        await kit.CreateAgentAsync("ok", empty: true);
        kit.Harness.FileSystem.DeleteDirectory(worktree);
        await kit.LinkedWorktreeAsync("ag");
        OrchestrationKit.Write(worktree, "b.txt", "two\na week of the agent's work\n");

        foreach (var file in new[] { kit.Layout.AgentRecordFile("ag"), kit.Layout.AgentRecordFile("gone") })
        {
            var record = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Assert.True(record.Remove("tree"));
            File.WriteAllText(file, record.ToJsonString());
        }

        var written = File.ReadAllText(kit.Layout.AgentRecordFile("ag"));

        foreach (var verb in new Func<Task<CommandOutcome>>[]
        {
            () => kit.FoldAsync("ag", apply: true),
            () => kit.Harness.AgentService.RebaseAsync(kit.Main, "o1", "ag", new RebaseRequest(), apply: true, Token),
            () => kit.DeleteAsync("ag", apply: true, discard: true),
        })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(verb);

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.Contains(why, refused.Message, StringComparison.Ordinal);
            Assert.Contains(kit.Layout.AgentRecordFile("ag"), refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal("two\na week of the agent's work\n", OrchestrationKit.Read(worktree, "b.txt"));
        Assert.Equal(written, File.ReadAllText(kit.Layout.AgentRecordFile("ag")));

        var listed = await kit.Harness.OrchestratorService.ListAsync(kit.Main, name: null, false, false, json: false, Token);

        Assert.Contains(listed.Details ?? [], line => line.Contains(why, StringComparison.Ordinal));
        Assert.Contains(listed.Details ?? [], line => line.Trim().StartsWith("ok  live at '", StringComparison.Ordinal));
        Assert.Equal((AgentStates.Deleted, null), (kit.Record("gone").State, kit.Record("gone").Tree));
    }

    /// <summary>
    /// A directory beside an orchestrator's agents that cannot be looked in, and one beside the orchestrator's own, stop
    /// neither list-orchestrator nor create-agent: each is said with its name and why, and the command goes on with the
    /// rest. Red where the failed look ends the listing both read.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatCannotBeLookedIn_StopsNeitherTheListingNorTheMakingOfAnAgent()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var below = Directory.CreateDirectory(kit.Worktree("x")).FullName;
        var odd = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(kit.Worktrees)!, "odd")).FullName;
        var closed = new UnlookedAt(
            new UnlookedAt(new UnlistableFileSystem(kit.Harness.FileSystem, odd), Path.Combine(odd, ".git")),
            Path.Combine(below, ".git"));
        string[] said =
        [
            $"list-worktree: WARN - 'o1/x' is not listed: '{below}' could not be looked in: {UnlookedAt.Why}.",
            $"list-worktree: WARN - 'odd' is not listed, nor any worktree below it: '{odd}' could not be looked in: {UnlookedAt.Why}.",
        ];

        var listed = await ListingOver(kit, closed).ListAsync(kit.Main, name: null, false, false, json: false, Token);

        Assert.True(listed.Succeeded, OrchestrationKit.Describe(listed));
        Assert.Contains(listed.Details ?? [], line => line.Trim().StartsWith($"ag  live at '{kit.Worktree("ag")}'", StringComparison.Ordinal));
        var first = kit.Harness.StandardError.ToString();
        Assert.All(said, line => Assert.Contains(line, first, StringComparison.Ordinal));

        var made = await kit.Harness.Agents(closed, kit.Harness.AnchorRegistryService)
            .CreateAsync(kit.Main, OrchestrationKit.Orchestrator, "new", "model-b", empty: true, session: null, Token);

        Assert.True(made.Succeeded, OrchestrationKit.Describe(made));
        Assert.True(Directory.Exists(Path.Combine(kit.Worktree("new"), ".git")));
        var second = kit.Harness.StandardError.ToString()[first.Length..];
        Assert.All(said, line => Assert.Contains(line, second, StringComparison.Ordinal));
    }

    /// <summary>The orchestrators' listing over <paramref name="fileSystem"/>, and the worktrees' that it reads.</summary>
    private static OrchestratorService ListingOver(OrchestrationKit kit, IFileSystem fileSystem)
        => new(
            kit.Harness.ContextLoader, kit.Harness.GitClient, fileSystem, kit.Harness.Platform, kit.Harness.Output, kit.Harness.Worktrees(fileSystem),
            kit.Harness.HostCopies, kit.Harness.OrchestrationStore, kit.Harness.OrchestrationLog, kit.Harness.ChildSessions, kit.Harness.Identity, TimeProvider.System);

    /// <summary>
    /// An agent's repository deleted with its agent leaves nothing in the main checkout: its directory, both keepalives,
    /// and no copy recorded on a host. One whose directory went before the deletion was asked has its keepalive forgotten
    /// all the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingAnAgent_ForgetsItsKeepalive_WhetherItsRepositoryWasThereOrNot(bool goneBefore)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("ag");

        if (goneBefore)
        {
            kit.Harness.FileSystem.DeleteDirectory(worktree);
        }

        var deleted = await kit.DeleteAsync("ag", apply: true, discard: true);

        Assert.True(deleted.Succeeded, OrchestrationKit.Describe(deleted));
        Assert.False(Directory.Exists(worktree));
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(kit.Main, ["for-each-ref", "refs/harness/"], Token)).StandardOutput);
        Assert.Empty(new Core.Sync.HostCopyRecord(kit.Harness.FileSystem, kit.Harness.Platform.PathComparison).Of(new Core.Repository.HarnessLayout(kit.Main, kit.Main), "o1--ag"));
    }
}
