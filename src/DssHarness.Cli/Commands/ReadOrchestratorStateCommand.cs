using System.CommandLine;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness read-orchestrator-state</c>.</summary>
internal static class ReadOrchestratorStateCommand
{
    internal const string Name = OrchestratorStateService.CommandName;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run whose state is read.");

    private static readonly Option<string[]> StepsOption = new("--steps")
    {
        Description = "The step instances asked for, ended ones among them, by their spellings as list-orchestrator --steps lists them - one the run does not hold refused, named; each that runs or waits where none is given. With --raw events, the steps whose events alone are given; with --raw stream, affected, output, handoff or notes, the one step whose it is.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> AllOption = new("--all")
    {
        Description = "Every step instance of the run, whatever its state.",
    };

    private static readonly Option<string?> RawOption = new("--raw")
    {
        Description = $"Give one record as it is written, rather than the state: the run's workflow.json (status), workflow-plan.jsonl (plan), steps.jsonl (steps) or events.jsonl (events), or one step's stored stream, the tests it chose for its changes with the change that brought each (affected), its output, handoff or notes. One of {string.Join(", ", OrchestratorStateService.RawNames)}.",
    };

    private static readonly Option<string?> ItemOption = new("--item")
    {
        Description = "One work item of the run, by its whole name as the plan and the status spell it, or by its instance's spelling where several share the name; a part of a name, or a name several have, is refused with the names to choose from. Alone: what it is to do, its steps in the order they began, and the files it changed.",
    };

    private static readonly Option<bool> TranscriptOption = new("--transcript")
    {
        Description = "With --item: what the agents that build, rework and review it said and thought, as far as their client gives it, each tool call as one line and each edit with its file, in order, and a call with no answer yet by how far it is.",
    };

    private static readonly Option<bool> FollowOption = new("--follow")
    {
        Description = "With --transcript: tell it as it is written, until the work item ends (0), the run is paused, stopped or left by its engine before that (21), or you interrupt it (130). Text only: --json reads on with --from.",
    };

    private static readonly Option<string?> DiffOption = new("--diff")
    {
        Description = "With --item: the diff of what the work item changed itself so far, folded or still in its worktree, new files among it and files git ignores not - of one file, or of every one where none is named. A file moved as it was is a rename; one moved and edited is one taken away and one added.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string?> FromOption = new("--from")
    {
        Description = $"Go on with a work item's transcript or its diff, or with a log read raw ({string.Join(", ", OrchestratorStateService.RawLogs)}) from where an earlier reading of it ended, as that reading answered it (next in --json); a log made again since, or code changed since, is refused (13).",
    };

    private static readonly Option<int?> LinesOption = new("--lines")
    {
        Description = "The most lines of a diff to give, or of a log to read - raw, those --steps leaves out counted, or for a transcript, its streams' lines; every one there is where it is not given.",
    };

    /// <summary>Its --json, which a read that stops before it reads anything answers with its document's shape for, holding nothing.</summary>
    private static readonly JsonAnswer JsonAnswerOfState = new(OrchestrationArguments.Json, (_, exitCode, summary, _, _) => OrchestratorStateReports.Stopped(exitCode, summary));

    internal static Command Create()
    {
        var command = new Command(Name, "What a workflow's run is doing now, read from its records: its plan, counted by status, and each step that runs or waits - or those asked for - with how long, by the clock, the last thing it said, whole, its agent's tool calls in flight with how far each is, and the legs it or a call runs: their tests passed, failed and skipped, of how many, and the tests running now. What a record does not tell is said untold, with why. --raw gives one record as written, a log from where an earlier reading ended. --item shows one work item of the run: what it is to do and its steps, what its agents say (--transcript), as they work (--follow), or its code so far (--diff). Reads only: nothing of the run is written.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(StepsOption);
        command.Options.Add(AllOption);
        command.Options.Add(RawOption);
        command.Options.Add(ItemOption);
        command.Options.Add(TranscriptOption);
        command.Options.Add(FollowOption);
        command.Options.Add(DiffOption);
        command.Options.Add(FromOption);
        command.Options.Add(LinesOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => Item(context.ParseResult) is { } ask
                ? context.Get<IOrchestratorItemService>().ReadAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), ask, context.Json, cancellationToken)
                : context.Get<IOrchestratorStateService>()
                .ReadAsync(
                    context.Directory,
                    context.ParseResult.GetRequiredValue(RunArgument),
                    context.ParseResult.GetValue(StepsOption),
                    context.ParseResult.GetValue(AllOption),
                    context.ParseResult.GetValue(RawOption),
                    context.ParseResult.GetValue(FromOption),
                    context.ParseResult.GetValue(LinesOption),
                    context.Json,
                    cancellationToken),
            JsonAnswerOfState);

        return command;
    }

    /// <summary>What is asked of one work item; null where nothing of one is.</summary>
    private static OrchestratorItemAsk? Item(ParseResult parsed)
    {
        bool Given(Option option) => parsed.GetResult(option) is { Implicit: false };

        return new Option[] { ItemOption, TranscriptOption, FollowOption, DiffOption }.Any(Given)
            ? new OrchestratorItemAsk(parsed.GetValue(ItemOption))
            {
                Transcript = parsed.GetValue(TranscriptOption),
                Follow = parsed.GetValue(FollowOption),
                Diff = Given(DiffOption),
                File = parsed.GetValue(DiffOption),
                From = parsed.GetValue(FromOption),
                Lines = parsed.GetValue(LinesOption),
                OfTheRun = [.. new Option[] { StepsOption, AllOption, RawOption }.Where(Given).Select(option => option.Name)],
            }
            : null;
    }
}
