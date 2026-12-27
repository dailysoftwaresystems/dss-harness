using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// A repository run through init, with everything committed and one orchestrator, <c>o1</c>, created: what every
/// orchestration test starts from.
/// </summary>
internal sealed class OrchestrationKit
{
    /// <summary>The orchestrator every test works with.</summary>
    public const string Orchestrator = "o1";

    /// <summary>
    /// The instances of a run whose ids are their spellings, as an earlier release named them: what a row hands a writer
    /// of the run's records that holds them to the run's instances, where the row names its instances by spelling.
    /// </summary>
    public static Core.Orchestration.Flow.FlowInstanceTree Spelt { get; } = new(keyed: false);

    /// <summary>
    /// The worktrees root init writes, an evidence root, and a path budget loose enough for a temporary directory's long
    /// name.
    /// </summary>
    public static readonly WorktreeSettings Settings = new()
    {
        Root = WorktreeSettings.SeededRoot,
        PathBudgetReserve = 5,
        PathBudgetMargin = 2,
        EvidenceRoots = ["evidence"],
    };

    /// <summary><see cref="Settings"/>, with another worktrees root or other evidence roots.</summary>
    public static WorktreeSettings SettingsWith(string? root = null, List<string>? evidenceRoots = null)
        => new()
        {
            Root = root ?? Settings.Root,
            PathBudgetReserve = Settings.PathBudgetReserve,
            PathBudgetMargin = Settings.PathBudgetMargin,
            EvidenceRoots = evidenceRoots ?? Settings.EvidenceRoots,
        };

    private OrchestrationKit(HarnessFactory harness, string main)
    {
        Harness = harness;
        Main = main;
    }

    public HarnessFactory Harness { get; }

    /// <summary>The main checkout.</summary>
    public string Main { get; }

    /// <summary>Where the orchestrator keeps what it and its agents hold.</summary>
    public OrchestratorLayout Layout => OrchestratorLayout.Of(new HarnessLayout(Main, Main), Orchestrator);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A repository holding <c>a.txt</c>, <c>b.txt</c> and <c>docs/x.md</c>, run through init with
    /// <paramref name="settings"/> and the hosts <paramref name="hosts"/> declares - each ssh host with its entry in
    /// sshItems - ignoring the evidence root, all of it committed, and orchestrator <c>o1</c> created - every program its
    /// services start passing through <paramref name="processes"/> where one is given, and every file they read through <paramref name="files"/>.
    /// </summary>
    public static async Task<OrchestrationKit> PrepareAsync(TempDirectory temp, int? parallel = null, WorktreeSettings? settings = null, HostsConfig? hosts = null, Func<IProcessRunner, IProcessRunner>? processes = null, Func<DssHarness.Core.FileSystem.IFileSystem, DssHarness.Core.FileSystem.IFileSystem>? files = null)
    {
        var harness = new HarnessFactory(processes: processes, files: files);
        var declared = hosts ?? new HostsConfig();

        await harness.InitializeHarnessAsync(
            temp.Path,
            Token,
            new HarnessConfig { Worktrees = settings ?? Settings, Hosts = declared, SshItems = [.. declared.Ssh.Keys] });
        temp.WriteFile("a.txt", "one\n");
        temp.WriteFile("b.txt", "two\n");
        temp.WriteFile(Path.Combine("docs", "x.md"), "x\n");

        // An evidence root holds what git ignores: a measurement is not source.
        File.AppendAllText(temp.Combine(".gitignore"), "/evidence/\n");
        await harness.CommitAllAsync(temp.Path, "files", Token);

        var created = await harness.OrchestratorService.CreateAsync(temp.Path, Orchestrator, "model-a", parallel, session: null, Token);
        Assert.True(created.Succeeded, Describe(created));

        return new OrchestrationKit(harness, temp.Path);
    }

    /// <summary>The directory the orchestrator's agents' worktrees are made in, under the worktrees root.</summary>
    public string Worktrees => WorktreeAddress.Plain(Orchestrator).PathUnder(Path.Combine(Main, Settings.Root));

    /// <summary>Where agent <paramref name="agent"/>'s worktree is.</summary>
    public string Worktree(string agent) => WorktreeAddress.Nested(Orchestrator, agent).PathUnder(Path.Combine(Main, Settings.Root));

    /// <summary>Creates agent <paramref name="agent"/>, failing the test where it is not created, and returns its worktree.</summary>
    public async Task<string> CreateAgentAsync(string agent, bool empty = false, string? session = null)
    {
        var created = await Harness.AgentService.CreateAsync(Main, Orchestrator, agent, "model-b", empty, session, Token);
        Assert.True(created.Succeeded, Describe(created));
        return Worktree(agent);
    }

    /// <summary>
    /// Creates agent <paramref name="agent"/> as an earlier version of the tool made every agent: its worktree one of git's
    /// linked worktrees, detached at its base, and its record naming no tree. Made as create-agent makes one, then its
    /// repository replaced by a linked worktree at the same commit and its record's tree taken out, so its seed and its
    /// directories are create-agent's own; the main tree is to hold nothing uncommitted, so nothing was handed to it.
    /// </summary>
    public async Task<string> CreateLegacyAgentAsync(string agent)
    {
        var worktree = await CreateAgentAsync(agent, empty: true);
        var record = Record(agent);

        Harness.FileSystem.DeleteDirectory(worktree);
        await GitAsync(Main, "worktree", "add", "--detach", worktree, record.Base!);
        Harness.OrchestrationStore.UpdateAgent(Layout, agent, current => current with { Tree = null });

        Assert.Null(Record(agent).Tree);
        return worktree;
    }

    /// <summary>
    /// Creates agent <paramref name="agent"/> that only reads - its tree made at the main checkout's HEAD, recording no
    /// session - failing the test where it is not created.
    /// </summary>
    public async Task CreateReadingAgentAsync(string agent)
    {
        var created = await Harness.AgentService.CreateAsync(
            new AgentCreateRequest(Main, Orchestrator, agent, "model-b", Empty: false, Session: null, ReadsOnly: true), Token);

        Assert.True(created.Outcome.Succeeded, Describe(created.Outcome));
    }

    public Task<CommandOutcome> FoldAsync(string agent, bool apply, params string[] settled)
        => FoldAsync(agent, apply, new FoldAllowances { Settled = settled });

    public Task<CommandOutcome> FoldAsync(string agent, bool apply, FoldAllowances allowances)
        => Harness.AgentService.FoldAsync(Main, Orchestrator, agent, allowances, apply, Token);

    public Task<CommandOutcome> DeleteAsync(string agent, bool apply, bool discard = false, params string[] settled)
        => DeleteAsync(agent, apply, new FoldAllowances { Settled = settled }, discard);

    public Task<CommandOutcome> DeleteAsync(string agent, bool apply, FoldAllowances allowances, bool discard = false)
        => Harness.AgentService.DeleteAsync(Main, Orchestrator, agent, allowances, apply, discard, Token);

    /// <summary>A fold let make the rows <paramref name="ids"/>, as --new names them.</summary>
    public static FoldAllowances Making(params string[] ids) => new() { New = ids };

    /// <summary>The agent's record.</summary>
    public AgentRecord Record(string agent) => Harness.OrchestrationStore.ReadAgent(Layout, agent)!;

    /// <summary>Writes <paramref name="text"/> to <paramref name="relative"/> under <paramref name="root"/>, making its directory.</summary>
    public static void Write(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public static string Read(string root, string relative) => File.ReadAllText(Path.Combine(root, relative));

    /// <summary>
    /// What a fold's apply records in the run's ledger of its folds under the main tree's lock as its write begins, and
    /// nothing after: what a crash part way through the write leaves of the intent <paramref name="id"/>.
    /// </summary>
    public static async Task WritingAsync(DssHarness.Core.Orchestration.Flow.FoldLedger ledger, OrchestratorLayout layout, string tree, string id)
    {
        using var hold = await MainTreeWriteLock.HoldAsync(tree, TestContext.Current.CancellationToken)
            ?? throw new OperationCanceledException("the test was stopped while it waited for the main tree");

        ledger.Writing(layout, id, hold);
    }

    /// <summary>
    /// What a fold's apply records in the run's ledger of its folds under the main tree's lock, once its write is done: that
    /// its write began, and what <paramref name="tree"/> holds now at each path its intent <paramref name="id"/> names -
    /// the test having written them.
    /// </summary>
    public static async Task WrittenAsync(DssHarness.Core.Orchestration.Flow.FoldLedger ledger, OrchestratorLayout layout, string tree, string id)
    {
        using var hold = await MainTreeWriteLock.HoldAsync(tree, TestContext.Current.CancellationToken)
            ?? throw new OperationCanceledException("the test was stopped while it waited for the main tree");
        var intent = new DssHarness.Core.Orchestration.Flow.FoldIntent(ledger, layout, id);

        intent.Writing(hold);
        await intent.WrittenAsync(tree, hold);
    }

    /// <summary>Files a row for <paramref name="agent"/>, one file for each cell given.</summary>
    public void FileRow(string agent, string id, IReadOnlyDictionary<string, string> cells)
        => WriteRow(Layout.RowsDirectory(agent), id, [.. cells.Select(cell => (cell.Key, cell.Value))]);

    /// <summary>Files a row in <paramref name="rowsDirectory"/>: a directory named <paramref name="id"/>, holding a file for each cell given.</summary>
    public static void WriteRow(string rowsDirectory, string id, params (string Cell, string Text)[] cells)
    {
        foreach (var (cell, text) in cells)
        {
            Write(Path.Combine(rowsDirectory, id), cell + AgentRows.CellExtension, text);
        }
    }

    /// <summary>An outcome's message and every detail, for a failed assertion to show.</summary>
    public static string Describe(CommandOutcome outcome)
        => string.Join(Environment.NewLine, [$"{outcome.ExitCode}: {outcome.Message}", .. outcome.Details ?? []]);

    /// <summary>Runs git in <paramref name="directory"/>, failing the test when git fails.</summary>
    public Task GitAsync(string directory, params string[] arguments) => Harness.RunGitAsync(directory, arguments, Token);
}
