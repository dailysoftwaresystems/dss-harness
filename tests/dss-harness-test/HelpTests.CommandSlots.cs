using DssHarness.Core.Execution;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// Help, the README and the architecture say which processes hold the process class's slots beside the shards - each
    /// heavy program a leg or an agent runs whole, for exactly its run: a leg's build phases and tests, a runner's steps, a
    /// set-up's lines, a sweep's builds and runs, a WSL leg's programs, an agent's commands, a typed up or down's line, which
    /// can end not-admitted - what is heavy, that this tool is never held so however it is spelt, and that the agent
    /// policy's command settings reach every engine run.
    /// </summary>
    [Fact]
    public void HeavyPrograms_AreSaidToHoldAProcessSlot_ForExactlyTheirRun()
    {
        var agents = Prose.Words(HelpText.Of("agent-clients").StandardOutput);
        var admission = Prose.Words(HelpText.Of("admission").StandardOutput);
        var setUps = Prose.Words(HelpText.Of("setups").StandardOutput);
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var (text, said) in new[]
        {
            (agents, "A command whose program builds or runs tests - a build one of the build adapters knows, dotnet run and watch among "
                + "them, which build first, but with --no-build, or a test runner one of the shard strategies knows ('dssharness help "
                + "shards'), read as the policy reads the command, through the shells, the wrappers and the runners it goes into - holds "
                + "one of this machine's process slots ('dssharness help admission') for exactly its run, waiting for one as a shard of a "
                + $"leg's tests does, and is told the slot's record in {LegAdmission.ProcessSlotVariable}; its answer says how long it "
                + "waited, and one not given a slot in the time its machine allows is not run."),
            (agents, "This tool - by its command or its package's name, run by dotnet tool run, dotnet tool exec or dnx, or as dotnet runs "
                + "a local tool - takes its own slots and is never held so, and a command that runs it beside such a program is refused, "
                + "naming both, to be run as two commands."),
            (admission, "the process class's capacity: how many heavy processes - shards of legs' tests (see 'dssharness help shards') and heavy "
                + "programs legs and agents run whole - the machine runs at once, of every command on it, at least 1"),
            (admission, "Heavy programs. The process class is asked as well by each heavy program a leg or an agent runs whole, for exactly "
                + "its run: each phase of a leg's build, its tests where they are not split, a runner's step and a set-up's line whose "
                + "program builds or runs tests, a mutation sweep's builds and runs - an arm's taken before its bound starts - and a "
                + "command an agent runs whose program builds or runs tests ('dssharness help agent-clients'). A leg in a WSL "
                + "distribution asks this machine for each, as it asks for its shards."),
            (admission, "So does a set-up's line a typed up or down runs ('dssharness help setups'): given none in maxWaitMinutes, the "
                + $"command is not-admitted, exit {LegExit.NotAdmitted}, and nothing ran."),
            (setUps, "A line whose program builds or runs tests first waits for one of this machine's process slots, and holds it while it "
                + "runs, as a leg's does ('dssharness help admission'): given none in maxWaitMinutes, the command is not-admitted, "
                + $"{LegExit.NotAdmitted}, and nothing ran. A line that runs this tool beside such a program is refused, 13."),
            (admission, "What is heavy is said in one place: a build one of the build adapters knows - dotnet run and watch among them, "
                + "which build first, but with --no-build - or a test runner one of the shard strategies knows. This tool, however it is "
                + "spelt, is never held so, and a command, step or line running it beside a heavy program is refused."),
            (admission, $"Each says nothing of a slot it took without a wait, and is told the slot's record in {LegAdmission.ProcessSlotVariable}: "
                + "a command of this tool it starts runs under that slot, as one a shard starts does. One not given its slot in the time its "
                + "rule allows is not-admitted, and never started."),
            (readme, "each class of unit - heavy legs, the shards of their tests and the heavy programs legs and agents run whole (`process`), "
                + "reasoning agents -"),
            (readme, "until the last has ended, and one for each heavy program it runs whole, as each runs."),
            (readme, "A heavy program a leg runs whole takes one of those slots too, for exactly its run - each phase of its build, its tests "
                + "where they are not split, a runner's step and a set-up's line whose program builds or runs tests, and a mutation sweep's "
                + "builds and runs; a leg in a WSL distribution asks this machine for each - and so does a command an agent runs whose "
                + "program builds or runs tests, read through `sh -c`, `pwsh -c`, `cmd /c` and the wrappers the policy strips. `dotnet run` "
                + "and `dotnet watch` build first, and are heavy but with `--no-build`. This tool takes its own slots, however it is spelt "
                + "(`dotnet tool run`, `dotnet tool exec`, `dnx`, `dotnet dssharness`), and a command, step or line running both is refused."),
            (readme, "`up` and `down` hold one too for a set-up's line whose program is heavy, as a leg's line does: given none in "
                + "`maxWaitMinutes`, they are `not-admitted`, exit 7, and nothing ran."),
            (architecture, "Beside the shards, each heavy program a leg or an agent runs whole holds one process slot for exactly its run, "
                + "taken by the one owner of running a program, the phase runner (`PhaseRequest.ProcessSlot`):"),
            (architecture, "A runner's step (`RunnerRunService`) and a set-up's line (`LegSetUps`) take one where their program is heavy "
                + "(`HeavyCommands.SlotOf`), asked as every unit of the leg's work is (`LegWork.AdmitUnit`); a set-up's up line given none "
                + "leaves its leg `not-admitted`."),
            (architecture, "A set-up's line a typed `up` or `down` runs (`SetUpService`) takes one the same way where its program is heavy, "
                + "by `CommandSlots` - the rule in force for its tree, charged to its repository - and given none ends the command "
                + "`not-admitted`, `7`, nothing run; one that runs this tool beside a heavy program is refused, `13`."),
            (architecture, "A line whose program builds or runs tests first waits for one of this machine's process slots and holds it while "
                + "it runs (*Which processes ask the process class*): given none in `maxWaitMinutes`, the command is `not-admitted`, `7`, "
                + "and nothing ran."),
            (architecture, "A mutation sweep's builds and runs take one each (`MutationLegRunner`), asked as its arms are, so one refused "
                + "stops the sweep asking: an arm's run takes its slot before its bound starts (`ArmRunRequest.ProcessSlot`), so no wait "
                + "counts against it, and a build not let start ends its arm `not-admitted` rather than judged on a build that never ran "
                + "(`BuildResult.NotLetStart`)."),
            (architecture, "A leg in a WSL distribution runs on this machine, whose slots it takes: its process there asks this machine for "
                + "each heavy program, by name, over the note its shards ask by (`ShardsNote.Unit`, sent `HostAgentRequest.AsksForSlots`), "
                + "and this machine holds the slot until that process says the program has ended, or the dispatch ends with it "
                + "(`DispatchedShards.Programs`); its process asks nothing of its own."),
            (architecture, "What is heavy has one owner, `HeavyCommands`, which asks the two recognitions there are: each shard strategy's "
                + "`Matches`, whose runner names the unit, then each build adapter's `Builds`"),
            (architecture, "This tool (`CommandAnalysis.NamesThisTool`: its command or its package's name, in any case, by any path, with a "
                + "version after `@`, run by `dotnet tool run`, `dotnet tool exec` or `dnx`, or as dotnet runs a local tool, `dotnet "
                + "dssharness`) is never held so"),
            (architecture, "the process class's askers are the shards of legs' tests and the heavy programs legs and agents run whole "
                + "(*Which processes ask the process class*)."),
            (architecture, "A heavy program a leg or an agent runs whole holds its process slot for its run alone and asks for nothing while "
                + "it holds it"),
            (architecture, "or a heavy program of a leg - a phase of its build, its tests whole, a runner's step, a set-up's up line - waited "
                + "so for a process slot, and never started"),
            (architecture, "(`AgentCommandSettings`, read from `agentPolicy` by the one builder of each kind of ground - `AgentStepGround` "
                + "for a step's, `SideTaskPolicy` for a side-task's - and carried to every run on it, `AgentPolicyGround.Commands`, which "
                + "`AgentStepRequest.Commands` reads;"),
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("the process class's askers are the shards of legs' tests alone", architecture, StringComparison.Ordinal);
        Assert.DoesNotContain("ask for none yet", architecture, StringComparison.Ordinal);
        Assert.DoesNotContain("and none for its build", readme, StringComparison.Ordinal);
    }
}
