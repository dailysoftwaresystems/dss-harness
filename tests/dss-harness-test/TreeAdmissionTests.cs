using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Repository;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What a program this tool starts outside any leg's work - a typed up or down's line - is admitted
/// by, and charged to: the rule in force for the tree it is charged to, the built-in rule where no section declares one, and
/// that tree's repository as its main checkout is spelt; none where the tree is in no initialised repository.
/// </summary>
public sealed class TreeAdmissionTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly string _main;
    private readonly string _worktree;

    public TreeAdmissionTests()
    {
        _main = Directory.CreateDirectory(_temp.Combine("main")).FullName;
        _worktree = Directory.CreateDirectory(_temp.Combine("worktree")).FullName;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A tree's units are admitted by the rule its config.json declares, or the built-in rule where it declares none, and are
    /// charged to its repository - a worktree's to its main checkout's - while a directory in no repository is admitted by
    /// what the machine's settings file declares, the built-in rule here, and charged to none.
    /// </summary>
    [Fact]
    public async Task ATreesUnits_AreAdmittedByItsRule_AndChargedToItsRepository()
    {
        var repository = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_main));

        var (declared, charged) = await Trees(new AdmissionSettings { Processes = 3, MaxWaitMinutes = 5 }).ChargedAsync(_worktree, Token);
        var (builtIn, chargedAlike) = await Trees(null).ChargedAsync(_worktree, Token);
        var (outside, none) = await Trees(new AdmissionSettings { Processes = 3 }).ChargedAsync(_temp.Combine("elsewhere"), Token);

        Assert.Equal(((int?)3, TimeSpan.FromMinutes(5), (string?)repository), (declared.Processes, declared.MaxWait, charged));
        Assert.Equal((AdmissionSettings.BuiltInRule, (string?)repository), (builtIn, chargedAlike));
        Assert.Equal((AdmissionSettings.BuiltInRule, (string?)null), (outside, none));
    }

    /// <summary>
    /// What production takes a command's process slots by asks by the rule the tree's config.json declares: one slot there,
    /// held by another command, and a command that does not wait is refused at once, naming that one slot.
    /// </summary>
    [Fact]
    public async Task ACommandsSlot_IsAskedByTheRuleItsTreeDeclares()
    {
        var record = _temp.Combine("state", "admission.json");
        var queue = new MachineDispatchQueue(_harness.FileSystem, _harness.Output, _harness.Identity, record);
        using var other = queue.Ask("run-other", "test", "other/s1of1", "local", "/src/other", null, 1, null, "/src/other", @class: DispatchClassName.Process);
        var slots = CommandSlots.Of(
            AdmissionKit.Admission(queue, new ScriptedGauge(10), new ManualClock()),
            Trees(new AdmissionSettings { Processes = 1 }),
            _harness.FileSystem,
            _harness.Platform);

        queue.Look(other);

        using var refused = await slots.TakeAsync("run", "down", "set-up a down", _worktree, _worktree, waits: false, why: null, _ => { }, Token);

        Assert.StartsWith("not admitted without a wait for one of this machine's 1 process slot(s), held by ", refused!.Refusal, StringComparison.Ordinal);
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// The rule of the tree <see cref="_worktree"/>, a worktree of <see cref="_main"/> whose config.json declares
    /// <paramref name="admission"/> for this machine, read beside a settings file that declares nothing; every other
    /// directory is in no repository.
    /// </summary>
    private TreeAdmission Trees(AdmissionSettings? admission)
    {
        var locator = Substitute.For<IRepositoryLocator>();

        locator.LocateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<HarnessLayout?>(call.ArgAt<string>(0) == _worktree ? new HarnessLayout(_worktree, _main) : null));

        return new TreeAdmission(
            HostDoubles.MachineSettings(_harness.FileSystem),
            locator,
            HostDoubles.Loader(new HarnessConfig { Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = admission } } }, _worktree, _main));
    }
}
