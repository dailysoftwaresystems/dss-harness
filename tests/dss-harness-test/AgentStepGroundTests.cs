using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// The policy's ground of one reason step (<see cref="AgentStepGround"/>): where it works and what it may write - a
/// worktree agent writes its worktree, a read-only one its own tree and its work directory and reads the main checkout
/// too - and every restriction that applies to it, from the configuration, its definition and its step together.
/// </summary>
public sealed class AgentStepGroundTests
{
    /// <summary>The run's inputs, in the run's directory every workspace here names: a root every agent of the run reads.</summary>
    private static readonly string Inputs = Path.Combine("C:/source/repo/.orchestrators/r1", "inputs");

    /// <summary>What the run's agents downloaded, that run's directory alone, in the main checkout.</summary>
    private static readonly string Downloaded = Path.Combine("C:/source/repo", ".downloads", "r1-20261225-123005");

    private static readonly DssHarness.Core.Repository.RunDownloads Downloads = DssHarness.Core.Repository.RunDownloads.OfRun("C:/source/repo", "r1", new DateTimeOffset(2026, 12, 25, 12, 30, 5, TimeSpan.Zero));

    /// <summary>
    /// An agent whose work is folded writes its worktree and its work directory and reads them, the main checkout unread -
    /// and reads the run's inputs besides, the copies of the files the run's own file inputs named as it started, which
    /// its worktree, cut from the run's start commit, does not hold where they were never committed.
    /// </summary>
    [Fact]
    public void AnAgentWithAWorktreeWritesIt_AndItsWorkDirectory_ReadsTheRunsInputs_TheMainTreeUnread()
    {
        var ground = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(),
            new AgentWorkspace("C:/trees/w1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/w1", "C:/source/repo/.orchestrators/r1") { Downloads = Downloads },
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal("C:/trees/w1", ground.WorkingDirectory);
        Assert.Equal(["C:/trees/w1", "C:/runs/r1/agents/a1/work", Inputs, Downloaded], ground.ReadRoots);
        Assert.Equal(["C:/trees/w1", "C:/runs/r1/agents/a1/work"], ground.WritableRoots);
    }

    /// <summary>
    /// A run's own file input is decided on an agent's read of the main checkout, built by the one builder of an agent's
    /// ground: the main checkout its one root and its working directory, nothing written, and every place no agent's read
    /// reaches as on every agent's ground - the main checkout's credential slots, the Claude Code directories, the places
    /// the user keeps credentials in - and the configuration's restrictions, so a file input names nothing an agent of the
    /// run could not read, yet every agent reads its copy.
    /// </summary>
    [Fact]
    public void AFileInputsGround_IsAnAgentsReadOfTheMainCheckout_WithEveryPlaceNoAgentsReadReaches()
    {
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Restrictions = ["Read(private/**)"] } };
        var hidden = new DssHarness.Core.Agents.Isolation.HiddenGround(["C:/home/.claude"], [new("C:/source/repo/deploy/keys", Directory: true)], []);

        var ground = AgentStepGround.OfFileInputs(config, "C:/source/repo", hidden);
        var agents = AgentStepGround.Of(
            config,
            definition: null,
            Step(),
            new AgentWorkspace(null, "C:/source/repo/.orchestrators/r1/work/a1", "C:/source/repo", [], "C:/source/repo/.orchestrators/r1/work/a1", "C:/source/repo/.orchestrators/r1") { Downloads = Downloads },
            webSearchGiven: false,
            hidden,
            readsOnly: true);

        Assert.Equal("C:/source/repo", ground.WorkingDirectory);
        Assert.Equal((0, 0), (ground.ReadRoots.Count, ground.WritableRoots.Count));
        Assert.Null(ground.RunDirectory);
        Assert.Equal(agents.SlotDirectories, ground.SlotDirectories);
        Assert.Same(agents.Hidden, ground.Hidden);
        Assert.Equal(agents.Restrictions, ground.Restrictions);
        Assert.Equal([new AgentRestriction("Read(private/**)", AgentPolicySource.Config)], ground.Restrictions);
        Assert.Contains(AgentCapability.Read, ground.Capabilities);
    }

    /// <summary>
    /// A read-only agent works in a tree of its own: it starts there and writes it and its work directory - whatever its
    /// definition's <c>writes</c> says, for its tree is scratch nothing folds, where it builds and tests - and reads the
    /// main checkout beside it, whose run records and logs it is pointed at, and the run's inputs; its trees are its own and
    /// the main checkout, as a builder's are. The advisor working in that tree, a run that only reads, writes its work
    /// directory alone.
    /// </summary>
    [Fact]
    public void AReadOnlyAgentWorksInItsOwnTree_WritesItAndItsWorkDirectory_AndReadsTheMainCheckout()
    {
        var tree = new AgentWorkspace("C:/trees/o1/a1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/o1/a1", "C:/source/repo/.orchestrators/r1") { OnlyReads = true, Downloads = Downloads };
        var writesNothing = new AgentDefinition("reviewer", "what it is for", "the system prompt", Writes: false);

        foreach (var definition in new[] { Definition(), writesNothing })
        {
            var ground = AgentStepGround.Of(new HarnessConfig(), definition, Step(), tree, webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

            Assert.Equal("C:/trees/o1/a1", ground.WorkingDirectory);
            Assert.Equal(["C:/trees/o1/a1", "C:/runs/r1/agents/a1/work", "C:/source/repo", Inputs, Downloaded], ground.ReadRoots);
            Assert.Equal(["C:/trees/o1/a1", "C:/runs/r1/agents/a1/work"], ground.WritableRoots);
            Assert.Equal(["C:/trees/o1/a1", "C:/source/repo"], ground.Trees);
        }

        var advice = AgentStepGround.Of(new HarnessConfig(), writesNothing, Step(), tree with { WorkDirectory = "C:/runs/r1/advice/1/work" }, webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None, readsOnly: true);

        Assert.Equal(["C:/runs/r1/advice/1/work"], advice.WritableRoots);
        Assert.Equal(["C:/trees/o1/a1", "C:/runs/r1/advice/1/work", "C:/source/repo", Inputs, Downloaded], advice.ReadRoots);
    }

    /// <summary>
    /// An agent that only reads, whose step names the commit it works at, reads of the main checkout the run's records and the
    /// legs' logs, and no file of the repository's: a fold writes those while it reads. What a rule of the configuration refuses
    /// beneath the main checkout stays refused there. Red where the main checkout is a root of it, and where the rule is matched
    /// relative to its roots alone.
    /// </summary>
    [Fact]
    public void AReadOnlyAgentAtACommitItsStepNames_ReadsNoFileOfTheMainTree_ButTheRunsRecordsAndTheLegsLogs()
    {
        using var main = new TempDirectory();
        var worktree = Path.Combine(main.Path, ".harness-config", "worktrees", "r1", "a1");
        var run = Path.Combine(main.Path, ".orchestrators", "r1");
        var work = Path.Combine(run, "agents", "a1", "work");
        main.WriteFile("src/b.cs", "half folded");
        main.WriteFile(".orchestrators/r1/flow.json", "{}");
        main.WriteFile(".orchestrators/r1/kept/private.json", "{}");
        main.WriteFile(".orchestrators/r2/flow.json", "{}");
        main.WriteFile(".harness-config/runs/1/test.log", "red");
        Directory.CreateDirectory(Path.Combine(worktree, "src"));
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(worktree, "src", "b.cs"), "as the commit holds it");
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Restrictions = ["Read(.orchestrators/r1/kept/**)"] } };

        // As every file tool of the agent decides a place: held to its roots, then asked of its policy.
        string? Refused(string? commit, string path)
        {
            var ground = AgentStepGround.Of(config, Definition(), Step() with { Commit = commit }, new AgentWorkspace(worktree, work, main.Path, [], worktree, run) { OnlyReads = true }, webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
            return DssHarness.Core.Agents.Runtime.DecidedPlaces.On(new PhysicalFileSystem(FilePermissionsFactory.Create()), HostDoubles.Platform(), ground).Read(Path.Combine(main.Path, path)).Denied?.Rule;
        }

        foreach (var path in new[] { ".harness-config/worktrees/r1/a1/src/b.cs", ".orchestrators/r1/flow.json", ".harness-config/runs/1/test.log" })
        {
            Assert.Equal((path, null, null), (path, Refused(null, path), Refused("abc123", path)));
        }

        foreach (var path in new[] { "src/b.cs", ".orchestrators/r2/flow.json" })
        {
            Assert.Equal((path, null, DssHarness.Core.Agents.Runtime.ConfinedPaths.RootsRule), (path, Refused(null, path), Refused("abc123", path)));
        }

        foreach (var commit in new[] { null, "abc123" })
        {
            Assert.Contains("Read(.orchestrators/r1/kept/**)", Refused(commit, ".orchestrators/r1/kept/private.json"), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A run with no tree - a read-only agent whose record an older tool wrote, naming none, until its step's start makes
    /// one - reads the main checkout and the run's inputs, and writes its work directory alone.
    /// </summary>
    [Fact]
    public void ARunWithNoTree_ReadsTheMainCheckout_AndWritesItsWorkDirectoryAlone()
    {
        var ground = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(),
            new AgentWorkspace(null, "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/runs/r1/agents/a1/work", "C:/source/repo/.orchestrators/r1") { Downloads = Downloads },
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal(["C:/runs/r1/agents/a1/work", "C:/source/repo", Inputs, Downloaded], ground.ReadRoots);
        Assert.Equal(["C:/runs/r1/agents/a1/work"], ground.WritableRoots);
    }

    [Fact]
    public void EveryRestrictionAppliesTogether_FromTheConfigurationTheDefinitionAndTheStep()
    {
        var ground = AgentStepGround.Of(
            new HarnessConfig { AgentPolicy = new AgentPolicyConfig { Restrictions = ["Web(pastebin.com)"] } },
            Definition(restrictions: ["Write(.github/**)"]),
            Step(restrictions: ["Read(secrets/**)"]),
            Workspace(),
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal(
            [
                ("Web(pastebin.com)", AgentPolicySource.Config),
                ("Write(.github/**)", AgentPolicySource.Agent),
                ("Read(secrets/**)", AgentPolicySource.Agent),
            ],
            ground.Restrictions.Select(one => (one.Text, one.Source)));
    }

    [Fact]
    public void TheWebCapabilityIsKeptOnlyWhereTheRunIsGivenASearch()
    {
        var without = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var with = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: true, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal([AgentCapability.Read, AgentCapability.Write, AgentCapability.Run], without.Capabilities);
        Assert.Equal([AgentCapability.Read, AgentCapability.Write, AgentCapability.Run, AgentCapability.Web], with.Capabilities);
    }

    [Fact]
    public void TheStepsWritesNarrowItsWritableRoots_WhereItNamesThem()
    {
        var narrowed = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(writes: new FlowList(["src/**"], Expression: null)),
            Workspace(),
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal(["src/**"], narrowed.Writes);

        var open = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Null(open.Writes);
    }

    /// <summary>
    /// An agent whose definition says <c>writes: false</c>, and a run that only reads - the run's advisor - work in the
    /// worktree and never write it: the work directory is all either writes, and the worktree is still read and worked
    /// in.
    /// </summary>
    [Fact]
    public void ADefinitionThatWritesNothing_AndARunThatOnlyReads_LeaveTheWorktreeUnwritten()
    {
        var readOnly = new AgentDefinition("planner", "what it is for", "the system prompt", Writes: false);
        var byDefinition = AgentStepGround.Of(new HarnessConfig(), readOnly, Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var byRun = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None, readsOnly: true);

        foreach (var ground in new[] { byDefinition, byRun })
        {
            Assert.Equal(["C:/runs/r1/agents/a1/work"], ground.WritableRoots);
            Assert.Equal("C:/trees/w1", ground.WorkingDirectory);
            Assert.Equal(["C:/trees/w1", "C:/runs/r1/agents/a1/work", Inputs, Downloaded], ground.ReadRoots);
        }
    }

    /// <summary>
    /// Every credential slot of the main checkout is guarded on a step's ground - each of the layout's slots, under the
    /// main checkout, never one alone - and on a side-task's, by the same list.
    /// </summary>
    [Fact]
    public void EveryCredentialSlotOfTheMainCheckout_IsGuarded_OnAStepsGroundAndASideTasks()
    {
        var ground = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var side = DssHarness.Core.Agents.SideTasks.SideTaskPolicy.Ground(new DssHarness.Core.Repository.HarnessLayout("C:/source/repo", "C:/source/repo"), new HarnessConfig(), DssHarness.Core.Agents.Isolation.HiddenGround.None);

        string[] every =
        [
            Path.Combine("C:/source/repo", ".harness-config", "sshItems"),
            Path.Combine("C:/source/repo", ".harness-config", "wslDistros"),
            Path.Combine("C:/source/repo", ".harness-config", "runner", ".env"),
            Path.Combine("C:/source/repo", ".harness-config", "runner", ".secrets"),
            Path.Combine("C:/source/repo", ".harness-config", "workflows", ".env"),
        ];

        Assert.Equal(every, ground.SlotDirectories);
        Assert.Equal(every, side.SlotDirectories);

        // Those of the agent's own tree are guarded apart, and the main checkout's own are not named twice.
        Assert.Equal(DssHarness.Core.Repository.HarnessLayout.SecretSlotDirectoriesUnder("C:/trees/w1"), ground.TreeSlots);
        Assert.Empty(side.TreeSlots);
    }

    /// <summary>
    /// The tool's own state a step's ground guards is each state path under the tree it works in - the configured
    /// worktrees root among them - and always under the main checkout, whose run records and other worktrees a command
    /// reaches from the worktree; never either tree itself. Both trees are the ones whose git's own files no command
    /// writes; a run with no tree of its own has the main checkout as its one tree.
    /// </summary>
    [Fact]
    public void TheStateGuarded_IsEachStatePathUnderEachTree_TheMainCheckoutAlways_NeverATreeItself()
    {
        var ground = AgentStepGround.Of(new HarnessConfig(), Definition(), Step(), Workspace(), webSearchGiven: false, hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var statePaths = DssHarness.Core.Repository.HarnessLayout.StatePaths(WorktreeSettings.DefaultRoot);

        Assert.Equal(
            [.. statePaths.Select(path => Path.Combine("C:/trees/w1", path)), .. statePaths.Select(path => Path.Combine("C:/source/repo", path))],
            ground.StateDirectories);
        Assert.Equal(["C:/trees/w1", "C:/source/repo"], ground.Trees);

        var treeless = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(),
            new AgentWorkspace(null, "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/runs/r1/agents/a1/work", "C:/source/repo/.orchestrators/r1") { Downloads = Downloads },
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal([.. statePaths.Select(path => Path.Combine("C:/source/repo", path))], treeless.StateDirectories);
        Assert.Equal(["C:/source/repo"], treeless.Trees);
    }

    /// <summary>
    /// From a worktree, a file tool's write reaches none of the main checkout's own: its git's files - the hooks every
    /// worktree runs - the run's records, another agent's worktree; the agent's own worktree and its work directory,
    /// under the run's records, it writes.
    /// </summary>
    [Fact]
    public void AWorktreeStepsWrite_ReachesNoneOfTheMainCheckoutsOwn_ItsWorktreeAndWorkDirectoryItWrites()
    {
        using var main = new TempDirectory();
        var worktree = Path.Combine(main.Path, ".harness-config", "worktrees", "w1");
        var other = Path.Combine(main.Path, ".harness-config", "worktrees", "w2");
        var run = Path.Combine(main.Path, ".orchestrators", "r1");
        var work = Path.Combine(run, "agents", "a1", "work");

        foreach (var directory in new[] { worktree, other, work, Path.Combine(main.Path, ".git", "hooks") })
        {
            Directory.CreateDirectory(directory);
        }

        var ground = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(),
            new AgentWorkspace(worktree, work, main.Path, [], worktree, run),
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var policy = new AgentPolicy(new PhysicalFileSystem(FilePermissionsFactory.Create()), HostDoubles.Platform(), ground);
        var whole = Path.GetFullPath(main.Path).Replace('\\', '/');

        foreach (var (path, rule) in new[]
        {
            ("../../../.git/hooks/pre-commit", AgentPolicy.GitsOwnRule),
            ($"{whole}/.git/hooks/pre-commit", AgentPolicy.GitsOwnRule),
            ($"{whole}/.orchestrators/r1/flow.json", "the tool's own state"),
            ($"{whole}/.harness-config/worktrees/w2/f", "the tool's own state"),
            ($"{whole}/.harness-config/workflows/.env/new.env", "the credential slots"),

            // Its own worktree's slots too, as the main checkout's.
            (".harness-config/workflows/.env/new.env", "the credential slots"),
            (".harness-config/sshItems/h/.env", "the credential slots"),
        })
        {
            Assert.Equal(rule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule);
        }

        foreach (var path in new[] { "notes.md", $"{work.Replace('\\', '/')}/notes.md" })
        {
            Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(path));
        }
    }

    /// <summary>
    /// On Linux, which tells two spellings of a name apart letter by letter, an agent's worktree spelt in another letter
    /// case than the main checkout is another tree, by the one rule of whether two paths are one place
    /// (<see cref="PathCase.Compared"/>): the step's ground keeps both trees and seals the tool's state under each.
    /// </summary>
    [Fact]
    public void AWorktreeSpeltInAnotherCaseThanTheMainCheckout_IsAnotherTree_ItsStateSealed_WhereTheSystemTellsTheCasesApart()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux tells two spellings of a name apart letter by letter.");

        var ground = AgentStepGround.Of(
            new HarnessConfig(),
            Definition(),
            Step(),
            new AgentWorkspace("/src/App", "/src/app/.o/r1/agents/a1/work", "/src/app", [], "/src/App", "/src/app/.o/r1"),
            webSearchGiven: false,
            hidden: DssHarness.Core.Agents.Isolation.HiddenGround.None);

        Assert.Equal(["/src/App", "/src/app"], ground.Trees);
        Assert.Equal(
            [.. HarnessLayout.StatePathsUnder("/src/App", WorktreeSettings.DefaultRoot), .. HarnessLayout.StatePathsUnder("/src/app", WorktreeSettings.DefaultRoot)],
            ground.StateDirectories);
    }

    /// <summary>A workspace over a worktree, the shape most of the tests use.</summary>
    private static AgentWorkspace Workspace()
        => new("C:/trees/w1", "C:/runs/r1/agents/a1/work", "C:/source/repo", [], "C:/trees/w1", "C:/source/repo/.orchestrators/r1") { Downloads = Downloads };

    /// <summary>An agent definition, with what a test changes of it.</summary>
    private static AgentDefinition Definition(IReadOnlyList<string>? restrictions = null)
        => new("planner", "what it is for", "the system prompt", Restrictions: restrictions);

    /// <summary>A reason step, with what a test changes of it.</summary>
    private static WorkflowStep Step(IReadOnlyList<string>? restrictions = null, FlowList? writes = null)
        => new()
        {
            Name = "plan",
            Type = "reason",
            Prompt = "prompts/plan.md",
            Restrictions = restrictions ?? [],
            Writes = writes,
        };
}
