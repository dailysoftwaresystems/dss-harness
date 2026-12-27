using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>What agents left in the main checkout that no commit took, told by the harness itself (<see cref="AgentsWork"/>).</summary>
public sealed class AgentsWorkTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// What a side-task's agent changes counts from its first launch until a commit takes those very paths; what a person had changed before is theirs, a commit of other files ends nothing, and
    /// then the record is gone. Red where the person's own change counts, or the agent's no more once anything is committed.
    /// </summary>
    [Fact]
    public async Task ASideTasksWork_StandsUntilItsOwnPathsAreCommitted_AndAPersonsBeforeItIsTheirs()
    {
        var (kit, layout, work) = await KitAsync();
        OrchestrationKit.Write(kit.Main, "persons.txt", "theirs\n");
        var owner = new SideTaskOwner(kit.Harness.FileSystem, kit.Harness.OrchestrationStore, kit.Harness.Identity);
        var (task, _, _) = owner.ClaimNew(layout.SideTasksDirectory, "s1", derived: false, name => new SideTaskRecord(name, DateTimeOffset.UnixEpoch));
        await work.BeginAsync(layout, "s1", Token);
        Assert.False(await work.StandsAsync(layout, Token));

        OrchestrationKit.Write(kit.Main, "agents.txt", "its\n");
        Assert.True(await work.StandsAsync(layout, Token));
        await work.EndAsync(layout, "s1", Token);
        owner.Release(task);
        Assert.True(await work.StandsAsync(layout, Token));

        await GitAsync(kit, "add", "persons.txt");
        await GitAsync(kit, "commit", "-qm", "theirs");
        Assert.True(await work.StandsAsync(layout, Token));

        // A person's own new change once it ended is no agent's, nor does it keep the agent's standing.
        OrchestrationKit.Write(kit.Main, "later.txt", "theirs\n");
        await GitAsync(kit, "add", "agents.txt");
        await GitAsync(kit, "commit", "-qm", "its");
        Assert.False(await work.StandsAsync(layout, Token));
        Assert.Empty(Records(layout));
    }

    /// <summary>Both paths of a file the agent moved are its. Red where the place it took the file from is not told.</summary>
    [Fact]
    public async Task AFileTheAgentMoved_IsItsAtBothPaths()
    {
        var (kit, layout, work) = await KitAsync();
        OrchestrationKit.Write(kit.Main, "old.txt", "one\ntwo\nthree\n");
        await kit.Harness.CommitAllAsync(kit.Main, "old", Token);
        await work.BeginAsync(layout, "s1", Token);
        await GitAsync(kit, "mv", "old.txt", "new.txt");
        await work.EndAsync(layout, "s1", Token);

        Assert.Equal(["new.txt", "old.txt"], JsonStateFile.Read<AgentsWorkRecord>(kit.Harness.FileSystem, Assert.Single(Records(layout)))!.Left);
    }

    /// <summary>
    /// One whose process went is ended by the next that asks, as it stands: what it left counts, what a person changes after does not. Opened again, what it left before is its still. Red where it stays open, and
    /// takes every change of a person's for its own.
    /// </summary>
    [Fact]
    public async Task OneWhoseProcessWent_IsEndedAsItStands_AndOpenedAgainKeepsWhatItLeft()
    {
        var (kit, layout, work) = await KitAsync();
        await work.BeginAsync(layout, "s1", Token);
        OrchestrationKit.Write(kit.Main, "agents.txt", "its\n");
        Assert.True(await work.StandsAsync(layout, Token));
        OrchestrationKit.Write(kit.Main, "later.txt", "theirs\n");

        await work.BeginAsync(layout, "s1", Token);
        var again = JsonStateFile.Read<AgentsWorkRecord>(kit.Harness.FileSystem, Assert.Single(Records(layout)))!;
        Assert.Equal(["later.txt"], again.Found.Select(found => found.Path));
        await work.EndAsync(layout, "s1", Token);
        File.Delete(Path.Combine(kit.Main, "agents.txt"));

        Assert.False(await work.StandsAsync(layout, Token));
    }

    /// <summary>A record that does not read, one of a newer form, and a side-task said to be open that has none, count as agents' work while anything stands changed. Red where any is passed over.</summary>
    [Theory]
    [InlineData("no record")]
    [InlineData("{\"format\":2,\"by\":\"side-task 's1'\",\"since\":null,\"open\":false,\"found\":[],\"left\":[]}")]
    [InlineData(null)]
    public async Task WhatDoesNotRead_IsAgentsWork(string? record)
    {
        var (kit, layout, work) = await KitAsync();

        if (record is null)
        {
            var task = SideTaskLayout.Of(layout, "s1");
            JsonStateFile.Write(kit.Harness.FileSystem, task.TaskFile, new SideTaskRecord("s1", DateTimeOffset.UnixEpoch), Token);
        }
        else
        {
            OrchestrationKit.Write(kit.Main, $"{HarnessLayout.AgentsWorkDirectoryRelative}/side-task-s1.json", record);
        }

        OrchestrationKit.Write(kit.Main, "any.txt", "theirs\n");

        Assert.True(await work.StandsAsync(layout, Token));
    }

    /// <summary>
    /// What a deleted run's folds owe a commit is kept past its ledger, until a commit takes it; where a fold of it was never settled, whatever stands changed is. Red where a deletion makes it a person's.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeletedRunsFolds_AreAgentsWorkStill_UntilTheyAreCommitted(bool unsettled)
    {
        var (kit, layout, work) = await KitAsync();
        Folded(kit, unsettled);
        OrchestrationKit.Write(kit.Main, "folded.txt", "its\n");
        Assert.True(await work.StandsAsync(layout, Token));

        var deleted = await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, OrchestrationKit.Orchestrator, deleteEvidence: true, Token);
        Assert.Equal(0, deleted.ExitCode);
        Assert.False(File.Exists(kit.Layout.FoldsFile));
        Assert.True(await work.StandsAsync(layout, Token));

        await kit.Harness.CommitAllAsync(kit.Main, "folded", Token);
        Assert.False(await work.StandsAsync(layout, Token));
        Assert.Empty(Records(layout));
    }

    /// <summary>
    /// A ledger found to owe nothing is not read again until it is added to, by any process. Red where each ask reads every run's ledger, or one added to since is taken for what it was.
    /// </summary>
    [Fact]
    public async Task ALedgerThatOwesNothing_IsNotReadAgain_UntilItIsAddedTo()
    {
        var (kit, layout, work) = await KitAsync();
        Folded(kit, unsettled: false);
        Assert.False(await work.StandsAsync(layout, Token));

        // As long as it was and ending as it did: only one read again would be found not to read.
        var ledger = await File.ReadAllBytesAsync(kit.Layout.FoldsFile, Token);
        var last = ledger.AsSpan(0, ledger.Length - 1).LastIndexOf((byte)'\n') + 1;
        Assert.True(last > 0);
        await File.WriteAllBytesAsync(kit.Layout.FoldsFile, [.. Enumerable.Repeat((byte)'x', last - 1), (byte)'\n', .. ledger[last..]], Token);
        Assert.False(await Work(new HarnessFactory()).StandsAsync(layout, Token));

        await File.AppendAllTextAsync(kit.Layout.FoldsFile, "more\n", Token);
        Assert.True(await Work(new HarnessFactory()).StandsAsync(layout, Token));
    }

    private static void Folded(OrchestrationKit kit, bool unsettled)
    {
        var time = DateTimeOffset.UnixEpoch;
        kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => new FlowFoldChange(Folds:
        [
            unsettled
                ? new FlowFoldEntry("f1", "fold", 1, "fold", "a1", "intended", time, [new FlowFoldPath("folded.txt", "written", null)], [])
                : new FlowFoldEntry("f1", "fold", 1, "fold", "a1", "applied", time, [new FlowFoldPath("folded.txt", "written", null, new string('a', 64), Changed: true)], [], SettledAt: time),
        ]));
    }

    private static IEnumerable<string> Records(HarnessLayout layout) => Directory.Exists(layout.AgentsWorkDirectory)
        ? Directory.EnumerateFiles(layout.AgentsWorkDirectory, "*.json").Where(file => !Path.GetFileName(file).StartsWith("ledger-", StringComparison.Ordinal)) : [];

    private static AgentsWork Work(HarnessFactory harness) => new(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, harness.Identity);

    private static async Task GitAsync(OrchestrationKit kit, params string[] arguments) => await kit.GitAsync(kit.Main, arguments);

    private async Task<(OrchestrationKit Kit, HarnessLayout Layout, AgentsWork Work)> KitAsync()
    {
        var kit = await OrchestrationKit.PrepareAsync(_temp);
        await kit.Harness.CommitAllAsync(kit.Main, "as it stands", Token);
        return (kit, new HarnessLayout(kit.Main, kit.Main), Work(kit.Harness));
    }
}
