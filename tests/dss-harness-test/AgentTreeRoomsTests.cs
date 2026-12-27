using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The room on the disk for the worktrees of a run's agents (<see cref="AgentTreeRooms"/>): what a commit's files come to, claimed in the record the
/// machine's heavy legs claim theirs in, so no run and no build counts what another was promised.
/// </summary>
public sealed class AgentTreeRoomsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What a commit's files come to is each file's own bytes together; a submodule's entry, which is no file, comes to nothing.</summary>
    [Fact]
    public async Task WhatACommitsFilesComeTo_IsEachFilesBytes_AndNoneForASubmodule()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        var first = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var before = (await harness.GitClient.SizeOfCheckOutAsync(temp.Path, first, Token)).Bytes;
        temp.WriteFile(Path.Combine("src", "naïve name.txt"), new string('x', 1234));
        temp.WriteFile("empty.txt", string.Empty);
        await harness.CommitAllAsync(temp.Path, "files", Token);
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{first},sub"], Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "a submodule"], Token);

        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        Assert.Equal(new(before + 1234, 0), await harness.GitClient.SizeOfCheckOutAsync(temp.Path, head, Token));
    }

    /// <summary>
    /// Of a sparse main checkout, what its patterns keep alone is counted, and the repository made for an agent there holds that alone, as the main checkout does. Red where every file of the commit is counted,
    /// or written out.
    /// </summary>
    [Fact]
    public async Task OfASparseCheckout_WhatItKeepsAloneIsCounted_AndWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile(Path.Combine("kept", "small.txt"), new string('x', 10));
        temp.WriteFile(Path.Combine("left", "large.txt"), new string('x', 5000));
        await harness.CommitAllAsync(temp.Path, "files", Token);
        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var whole = await harness.GitClient.SizeOfCheckOutAsync(temp.Path, head, Token);
        await harness.RunGitAsync(temp.Path, ["sparse-checkout", "set", "kept"], Token);

        Assert.Equal(new(whole.Bytes - 5000, 0), await harness.GitClient.SizeOfCheckOutAsync(temp.Path, head, Token));

        var tree = temp.Combine("trees", "r1", "a");
        var made = await new AgentRepositories(harness.GitClient, harness.FileSystem).MakeAsync(temp.Path, WorktreeAddress.Nested("r1", "a"), tree, Token);
        Assert.Null(made.Failure);
        Assert.True(File.Exists(Path.Combine(tree, "kept", "small.txt")));
        Assert.False(Directory.Exists(Path.Combine(tree, "left")));
    }

    /// <summary>
    /// A partial clone that holds none of a file says no size of it: that is counted apart, the rest is told, and nothing is fetched for either. Red where asking for the size brings the file in.
    /// </summary>
    [Fact]
    public async Task OfAPartialClone_WhatItDoesNotHoldIsCountedApart_AndNothingIsFetched()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var origin = Directory.CreateDirectory(temp.Combine("origin")).FullName;
        await harness.InitializeGitRepositoryAsync(origin, Token);
        await File.WriteAllTextAsync(Path.Combine(origin, "a.txt"), new string('x', 100), Token);
        await harness.CommitAllAsync(origin, "one", Token);
        await harness.RunGitAsync(origin, ["config", "uploadpack.allowFilter", "true"], Token);
        await harness.RunGitAsync(origin, ["config", "uploadpack.allowAnySHA1InWant", "true"], Token);
        var clone = temp.Combine("clone");
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", "--filter=blob:none", new Uri(origin).AbsoluteUri, clone], Token);
        var held = await harness.GitClient.SizeOfCheckOutAsync(clone, (await harness.GitClient.ResolveCommitAsync(clone, "HEAD", Token))!, Token);
        await File.WriteAllTextAsync(Path.Combine(origin, "b.txt"), new string('y', 200), Token);
        await harness.CommitAllAsync(origin, "two", Token);
        await harness.RunGitAsync(clone, ["fetch", "--quiet"], Token);
        var next = (await harness.GitClient.ResolveCommitAsync(clone, "FETCH_HEAD", Token))!;

        Assert.Equal(0, held.Untold);
        Assert.Equal(new(held.Bytes, 1), await harness.GitClient.SizeOfCheckOutAsync(clone, next, Token));
        Assert.Equal(new(held.Bytes, 1), await harness.GitClient.SizeOfCheckOutAsync(clone, next, Token));
    }

    /// <summary>A file Git LFS keeps comes to the size its pointer names where the configuration has it written, and to the pointer's own where none is set or it is told to skip.</summary>
    /// <param name="process">What the filter is set to; null for none.</param>
    /// <param name="written">Whether the file itself is what a checkout writes.</param>
    [Theory]
    [InlineData("git-lfs filter-process", true)]
    [InlineData("git-lfs filter-process --skip", false)]
    [InlineData(null, false)]
    public async Task AFileGitLfsKeeps_ComesToTheSizeItsPointerNames_WhereItIsWritten(string? process, bool written)
    {
        const string Pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 7000000\n";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);

        // Until the commits are made the pointer is staged as it stands, whatever the machine's own configuration has Git LFS do: git may stage a
        // file written in the same moment as its index once more, by its filter then, and a machine whose git is set for Git LFS need not have it.
        await harness.RunGitAsync(temp.Path, ["config", "filter.lfs.process", ""], Token);
        await harness.RunGitAsync(temp.Path, ["config", "filter.lfs.clean", "cat"], Token);
        await harness.RunGitAsync(temp.Path, ["config", "filter.lfs.required", "false"], Token);
        temp.WriteFile("other.txt", Pointer);
        temp.WriteFile("big.bin", Pointer.Replace("7000000", "8000000", StringComparison.Ordinal));
        await harness.CommitAllAsync(temp.Path, "files", Token);
        temp.WriteFile(".gitattributes", "*.bin filter=lfs -text\n");
        await harness.RunGitAsync(temp.Path, ["add", ".gitattributes"], Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "kept by Git LFS"], Token);
        await harness.RunGitAsync(temp.Path, ["config", "filter.lfs.smudge", process ?? "--skip"], Token);
        await harness.RunGitAsync(temp.Path, ["config", "filter.lfs.process", process ?? "--skip"], Token);
        var head = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token))!;
        var asPointers = (await harness.RunGitAsync(temp.Path, ["ls-tree", "-r", "-l", head], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Sum(line => long.Parse(line.Split('\t')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[3], System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(new(written ? asPointers - Pointer.Length + 8000000 : asPointers, 0), await harness.GitClient.SizeOfCheckOutAsync(temp.Path, head, Token));
    }

    /// <summary>
    /// Room for two worktrees, asked by two runs: the second of one run and the first of the other take it, a third is told what is needed, what is free and who claimed the rest, and
    /// asking alone claims nothing; it fits again once one is given back. A heavy leg's build counts what they claimed too.
    /// </summary>
    [Fact]
    public async Task WorktreesOfEveryRun_AndBuilds_ClaimOneRoom()
    {
        await using var kit = await Kit.OfAsync();
        kit.Room.FreeBytes = (2 * kit.Bytes) + (kit.Bytes / 2);
        var one = await kit.OfAsync("r1");
        var other = await kit.OfAsync("r2");

        Assert.Null(one.Short());
        Assert.Null(one.Take("i1"));
        Assert.Null(other.Take("i1"));
        var shortOf = one.Take("i2");
        Assert.NotNull(shortOf);
        var told = shortOf.Said;
        Assert.StartsWith("an agent's worktree needs ", told, StringComparison.Ordinal);
        Assert.Contains("claimed by ", told, StringComparison.Ordinal);
        Assert.Contains("r2", told, StringComparison.Ordinal);
        Assert.Equal(told, one.Short()?.Said);
        Assert.Contains(shortOf.Holders, holder => holder.Contains("r2", StringComparison.Ordinal));

        // A step that waits for it says who holds it, to a person; what a model is told of the run counts them.
        var waits = FlowWaits.Disk(shortOf);
        Assert.Contains("r2", waits, StringComparison.Ordinal);
        Assert.DoesNotContain("r2", FlowWaits.ForAModel(waits), StringComparison.Ordinal);
        Assert.StartsWith("room on the disk: an agent's worktree needs ", FlowWaits.ForAModel(waits), StringComparison.Ordinal);
        var flow = new FlowFile(2, "r1", "flow", "sha256:0", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [new FlowStepRecord("i2", "make", false, "NotStarted", 1, 1, [], [waits, "think"])], [], DateTimeOffset.UnixEpoch);
        Assert.Equal([FlowWaits.ForAModel(waits), "think"], Assert.Single(FlowPlaced.ForAModel(flow).Steps).WaitsOn);

        var place = kit.Queue.Ask("r3", "build", "linux", HostId.Local.ToString(), kit.Path, variant: null, slots: 1);
        Assert.False(kit.Queue.Claim(place, new RoomNeed(kit.Bytes, "as the test says", kit.Path, string.Empty), takeUnread: false).Fits);

        other.GiveBack("i1");
        Assert.Null(one.Short());
        Assert.True(kit.Queue.Claim(place, new RoomNeed(kit.Bytes, "as the test says", kit.Path, string.Empty), takeUnread: false).Fits);
        Assert.NotNull(one.Take("i2"));
        Assert.Empty(kit.Warned);
    }

    /// <summary>
    /// A run whose worktrees fill the disk, their claims given back, is one another run short of room waits for while it is at work, and claims nothing of what is free; once it can only wait
    /// itself, or its session is over, none does. Red where two runs that each wait hold each other.
    /// </summary>
    [Fact]
    public async Task ARunAtWork_ThatHoldsWorktrees_IsNamedToOthersShortOfRoom_TillItFreesNothing()
    {
        await using var kit = await Kit.OfAsync();
        kit.Room.FreeBytes = kit.Bytes;
        var one = await kit.OfAsync("r1");
        var other = await kit.OfAsync("r2");
        one.Works(atWork: true);
        other.Works(atWork: true);
        kit.Room.FreeBytes = 0;
        Assert.Empty(other.Short()!.Holders);
        kit.Room.FreeBytes = kit.Bytes;

        Assert.Null(one.Take("i1"));
        one.GiveBack("i1");
        Assert.Null(other.Short());
        kit.Room.FreeBytes = 0;
        var told = other.Short()!;
        Assert.Contains("r1", Assert.Single(told.Holders), StringComparison.Ordinal);
        Assert.Contains("holds worktrees of its own", told.Said, StringComparison.Ordinal);
        Assert.Empty(one.Short()!.Holders);

        one.Works(atWork: false);
        Assert.Empty(other.Short()!.Holders);
        one.Works(atWork: true);
        _ = Assert.Single(other.Short()!.Holders);
        Assert.Empty(kit.Warned);
    }

    /// <summary>What the repository's <c>admission.minFreeGiB</c> has a build leave free, a worktree leaves free too, and the wait says so; it is claimed by no one.</summary>
    [Fact]
    public async Task AWorktree_LeavesFreeWhatABuildDoes()
    {
        await using var kit = await Kit.OfAsync(minFreeGiB: 3);
        var room = await kit.OfAsync("r1");

        kit.Room.FreeBytes = (3 * AdmissionKit.Gibibyte) + kit.Bytes - 1;
        Assert.Contains("beside the 3 GiB its admission.minFreeGiB leaves free", room.Take("i1")?.Said, StringComparison.Ordinal);
        kit.Room.FreeBytes++;
        Assert.Null(room.Take("i1"));
    }

    /// <summary>A room nothing can read holds up no agent, and is said once, naming why.</summary>
    [Fact]
    public async Task ARoomThatCannotBeRead_HoldsUpNoAgent_AndIsSaidOnce()
    {
        await using var kit = await Kit.OfAsync();
        kit.Room.Unreadable = "the volume does not answer";
        var room = await kit.OfAsync("r1");

        Assert.Null(room.Take("i1"));
        Assert.Null(room.Take("i2"));
        var said = Assert.Single(kit.Warned);
        Assert.StartsWith("The room on the disk is not checked before a worktree of 'r1' is made: ", said, StringComparison.Ordinal);
        Assert.Contains("the volume does not answer", said, StringComparison.Ordinal);
    }

    /// <summary>A repository, a disk that holds what the test says, and the machine's record of claims.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private AgentTreeRooms? _rooms;
        private IHarnessContextLoader? _loader;

        public string Path => _temp.Path;

        public long Bytes { get; private set; }

        public ScriptedRoom Room { get; private set; } = null!;

        public MachineDispatchQueue Queue { get; private set; } = null!;

        public List<string> Warned { get; } = [];

        public static async Task<Kit> OfAsync(double? minFreeGiB = null)
        {
            var kit = new Kit();
            var harness = kit._harness;
            await harness.InitializeGitRepositoryAsync(kit.Path, Token);
            kit._loader = HostDoubles.Loader(
                new HarnessConfig { Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = minFreeGiB is { } leaves ? new AdmissionSettings { MinFreeGiB = leaves } : null } } },
                kit.Path,
                kit.Path);
            var locator = Substitute.For<IRepositoryLocator>();
            locator.LocateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(kit.Path, kit.Path)));
            kit.Room = new ScriptedRoom(harness.FileSystem, 50 * AdmissionKit.Gibibyte);
            kit.Queue = new MachineDispatchQueue(kit.Room, harness.Output, harness.Identity, kit._temp.Combine("state", "admission.json"));
            kit._rooms = new AgentTreeRooms(kit.Queue, kit.Room, harness.GitClient, new TreeAdmission(HostDoubles.MachineSettings(harness.FileSystem), locator, kit._loader));
            kit.Bytes = (await harness.GitClient.SizeOfCheckOutAsync(kit.Path, (await harness.GitClient.ResolveCommitAsync(kit.Path, "HEAD", Token))!, Token)).Bytes;
            return kit;
        }

        public async Task<IAgentTreeRoom> OfAsync(string run)
            => await _rooms!.OfAsync(await _loader!.LoadAsync(Path, Token), run, "run-orchestrator", Warned.Add, Token);

        public ValueTask DisposeAsync()
        {
            _temp.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
