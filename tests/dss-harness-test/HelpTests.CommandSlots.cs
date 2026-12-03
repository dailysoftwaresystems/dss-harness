using DssHarness.Core.Execution;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// Help, the README and the architecture say which processes hold the process class's slots beside the shards - each
    /// heavy program a leg or an agent runs whole, for exactly its run: a leg's build phases and tests, a runner's steps, a
    /// set-up's lines, a sweep's builds and runs, a WSL leg's programs, an agent's commands, a typed up's line, which can end
    /// not-admitted, and a down line, which never waits for one nor is refused one - what is heavy, what the reading cannot
    /// tell, that the reading is linear in the words, that this tool is never held so however it is spelt, and that the
    /// agent policy's command settings reach every engine run.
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
            (admission, "So does a set-up's up line a typed up runs ('dssharness help setups'): given none in maxWaitMinutes, the "
                + $"command is not-admitted, exit {LegExit.NotAdmitted}, and nothing ran. A set-up's down line - a leg's, or a typed "
                + "down's - never waits for a slot, nor is refused one: bringing a set-up down lowers the load, so it takes one free at "
                + "once, or runs without one, saying so."),
            (setUps, "An up line whose program builds or runs tests first waits for one of this machine's process slots, and holds it "
                + "while it runs, as a leg's does ('dssharness help admission'): given none in maxWaitMinutes, the command is "
                + $"not-admitted, {LegExit.NotAdmitted}, and nothing ran. A down line's never waits for one, nor is refused one - "
                + "bringing a set-up down lowers the load: it takes one free at once and holds it while it runs, or runs without one, "
                + "saying so; a leg's down line does the same. A line that runs this tool beside such a program is refused, 13."),
            (setUps, "brought down unless its line never started - as one stopped while it waits for a process slot never did."),
            (admission, "What is heavy is said in one place: a build one of the build adapters knows - dotnet run and watch among them, "
                + "which build first, but with --no-build - or a test runner one of the shard strategies knows; a program only asked "
                + "its version or its help is neither. A wrapper's and a runner's options are read by its own grammar (nice -n10, time -f, exec -a), "
                + "and a project's script npm, pnpm or yarn runs by its text, a script it runs followed. What the reading cannot tell - "
                + "a script it cannot parse, a wrapper's or a runner's option it does not know, a word the shell fills in where a build tool's or a "
                + "test runner's words decide, scripts that run each other round - is heavy by the program's name, a wait at most. "
                + "This tool, however it "
                + "is spelt, is never held so, and a command, step or line running it beside a heavy program is refused."),
            (agents, "A command whose words the policy's reading cannot tell - a wrapper's or a runner's option it does not know, a word the shell "
                + "fills in where a build tool's or a test runner's words decide - holds one by its program's name, a wait at most."),
            (admission, $"Each says nothing of a slot it took without a wait, and is told the slot's record in {LegAdmission.ProcessSlotVariable}: "
                + "a command of this tool it starts runs under that slot, as one a shard starts does. One not given its slot in the time its "
                + "rule allows is not-admitted, and never started."),
            (readme, "each class of unit - heavy legs, the shards of their tests and the heavy programs legs and agents run whole (`process`), "
                + "reasoning agents -"),
            (readme, "until the last has ended, and one for each heavy program it runs whole, as each runs."),
            (readme, "A heavy program a leg runs whole takes one of those slots too, for exactly its run - each phase of its build, its tests "
                + "where they are not split, a runner's step and a set-up's line whose program builds or runs tests, and a mutation sweep's "
                + "builds and runs; a leg in a WSL distribution asks this machine for each - and so does a command an agent runs whose "
                + "program builds or runs tests, read through `sh -c`, `pwsh -c`, `cmd /c` and its `start`, `cmake -E env`, `time` and "
                + "`chdir` and the wrappers the policy strips, each wrapper's and runner's options read by its own grammar (`nice -n10`, `time -f`, "
                + "`exec -a`), and through the scripts of a project's `package.json` that npm, pnpm or yarn runs, read by their text. "
                + "What that reading cannot tell - a script it cannot parse, a wrapper's or a runner's option it does not know, a word the shell fills "
                + "in where a build tool's or a test runner's words decide, scripts that run each other round - is heavy by the "
                + "program's name, a wait at most; a program only asked its version or "
                + "its help is not heavy. `dotnet run` and `dotnet watch` build first, and are heavy but with `--no-build`. This tool takes "
                + "its own slots, however it is spelt (`dotnet tool run`, `dotnet tool exec`, `dnx`, `dotnet dssharness`), and a command, "
                + "step or line running both is refused."),
            (readme, "`up` holds one too for a set-up's up line whose program is heavy, as a leg's line does: given none in "
                + "`maxWaitMinutes`, it is `not-admitted`, exit 7, and nothing ran. A down line - a leg's, or `down`'s - never waits for "
                + "one, nor is refused one: bringing a set-up down lowers the load, so it takes one free at once, or runs without one, "
                + "saying so."),
            (architecture, "Beside the shards, each heavy program a leg or an agent runs whole holds one process slot for exactly its run, "
                + "taken by the one owner of running a program, the phase runner (`PhaseRequest.ProcessSlot`):"),
            (architecture, "A runner's step (`RunnerRunService`) and a set-up's line (`LegSetUps`) take one where their program is heavy "
                + "(`HeavyCommands.SlotOf`), asked as every unit of the leg's work is (`LegWork.AdmitUnit`); a set-up's up line given none "
                + "leaves its leg `not-admitted`."),
            (architecture, "An up line's set-up is marked started only as its program is about to start, its slot held "
                + "(`PhaseRequest.Starting`): one stopped while it waits brought nothing up, and nothing is brought down for it."),
            (architecture, "A set-up's down line, which ends what an up line brought up, never waits for a slot and is never refused one "
                + "(`HeavyCommands.FreeSlotOf`, `FreeSlotAsync`): it takes one free at once, else runs without one, said on the leg's "
                + "line, and asks for none once its run is stopping"),
            (architecture, "A set-up's up line a typed `up` runs (`SetUpService`) takes one the same way where its program is heavy, by "
                + "`CommandSlots` - the rule in force for its tree, charged to its repository - and given none ends the command "
                + "`not-admitted`, `7`, nothing run; a typed `down`'s line takes one free at once or none, as a leg's down line does; one "
                + "that runs this tool beside a heavy program is refused, `13`."),
            (architecture, "An up line whose program builds or runs tests first waits for one of this machine's process slots and holds it "
                + "while it runs (*Which processes ask the process class*): given none in `maxWaitMinutes`, the command is "
                + "`not-admitted`, `7`, and nothing ran. A down line's never waits for one, nor is refused one - bringing a set-up down "
                + "lowers the load: it takes one free at once and holds it while it runs, or runs without one, saying so."),
            (architecture, "A run that only asks a program its version or its help - every option it is given such a question, at least "
                + "one - is not heavy, whichever program it is (`HeavyCommands.OnlyAsks`)."),
            (architecture, "Each command's words are walked once, through a view of them (`CommandWords`), wrappers stripped through views "
                + "too - what xargs fills in among its command's words read as such through a view as well (`CommandWords.Filled`), "
                + "however deep xargs stands in xargs - never a copy of the rest: each wrapper's and runner's own words read where it "
                + "stands, by its own grammar in one "
                + "table (`CommandAnalysis.WrapperReadings`), and the program they run in the end asked of the recognitions once; each "
                + "project script read once - linear in the words and the scripts read, however many wrappers stand in them, which the "
                + "steps it takes pin."),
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
        Assert.DoesNotContain("one that only asks a version or help is not heavy", architecture, StringComparison.Ordinal);
        Assert.DoesNotContain("`up` and `down` hold one too", readme, StringComparison.Ordinal);
    }
}
