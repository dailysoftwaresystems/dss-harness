using System.CommandLine;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness pause-orchestrator</c>.</summary>
internal static class PauseOrchestratorCommand
{
    internal const string Name = FlowService.PauseCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run to pause.");

    private static readonly Option<bool> AllOption = new("--all")
    {
        Description = "Stop the machine steps in progress too. Without it they finish: the run is paused as soon as its agents have handed off, and the engine's process stays only until it has recorded them. A build directory is kept either way.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "The safe pause, asked of the engine running the run: it waits until the pause is complete, names each handoff and each machine step still in progress, and exits 0.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(AllOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .PauseAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.ParseResult.GetValue(AllOption), context.Json, cancellationToken),
            FlowCommands.Answer);

        return command;
    }
}

/// <summary>Wires <c>DssHarness stop-orchestrator</c>.</summary>
internal static class StopOrchestratorCommand
{
    internal const string Name = FlowService.StopCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run to stop.");

    private static readonly Option<bool> NowOption = new("--now")
    {
        Description = "End the engine's process and all it started, without asking it - only an engine of this machine, and only the process its owner names by its start: for an engine that no longer answers. What its steps left running - a contained child's session, the process group of what its legs started - is ended with it, and a pause or a stop asked of it before is taken back.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "The hard stop, asked of the engine running the run and waited for 30 s: what is in flight is stopped where it stands; once a pause is complete, the machine steps it left running. --now ends the engine's process where it stands.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(NowOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .StopAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.ParseResult.GetValue(NowOption), context.Json, cancellationToken),
            FlowCommands.Answer);

        return command;
    }
}

/// <summary>Wires <c>DssHarness ask-orchestrator-status</c>.</summary>
internal static class AskOrchestratorStatusCommand
{
    internal const string Name = FlowService.AskStatusCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run to ask about.");

    internal static Command Create()
    {
        var command = new Command(Name, "The tool's own question of a run - what is happening now, what is done, what is left, what it waits for, and when it may finish - answered with the engine's facts and, where the workflow names a reporter, its words. Reads only: nothing of the run is written but the command's own record under the run's asks/, the only lock taken is the run's own section, held for the write of the command's record alone, and what the answer costs is the person's, never the run's. Where no model words the facts, they are still the answer, and the command says why no model did.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .AskStatusAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.Json, cancellationToken),
            FlowCommands.AskAnswer);

        return command;
    }
}

/// <summary>Wires <c>DssHarness read-orchestrator-report</c>.</summary>
internal static class ReadOrchestratorReportCommand
{
    internal const string Name = FlowService.ReadReportCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run whose report is read.");

    private static readonly Option<string[]> StepsOption = new("--steps")
    {
        Description = "The step instances whose rows alone the steps table keeps, by their spellings as list-orchestrator --steps lists them - one the run does not hold refused, named; every one where none is given.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<string?> ByOption = new("--by")
    {
        Description = $"What the totals' dollars are grouped by (totals.dollarsBy): {string.Join(", ", FlowRunReport.Groupings)}; {FlowRunReport.Groupings[0]} where none is given.",
    };

    private static readonly Option<int?> TopOption = new("--top")
    {
        Description = $"How many of the slowest, the most expensive and the most retried steps the signals name; defaults.report.top where none is given ({new FlowReportThresholds().Top.ToString(System.Globalization.CultureInfo.InvariantCulture)} where the config says none).",
    };

    private static readonly Option<bool> MarkdownOption = new("--markdown")
    {
        Description = "Answer as Markdown, for a pull request, a ticket or the clipboard.",
    };

    /// <summary>Its --json, which a read that stops before it reads anything answers with its report's shape for, holding nothing.</summary>
    private static readonly JsonAnswer JsonAnswerOfReport = new(OrchestrationArguments.Json, (_, exitCode, summary, _, _) => FlowReports.ReportStopped(exitCode, summary));

    internal static Command Create()
    {
        var command = new Command(Name, "A run's report, built from its records alone - the same bytes for the same records and the same state of its engine, never a model's words: what the run was and how it stands, what it spent, one row per step with its waits and its run, the chain of steps a faster run must shorten, every failed attempt, every attempt's answer kept nowhere in the run's record of affected tests, every question a person answered, what its reviews converged to, the tests each work item affected with what the graph missed, and the deterministic flags a reader starts from. A run still going is said so at the time of its last record, marked partial. Reads only: nothing of the run is written.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(StepsOption);
        command.Options.Add(ByOption);
        command.Options.Add(TopOption);
        command.Options.Add(MarkdownOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .ReadReportAsync(
                    context.Directory,
                    context.ParseResult.GetRequiredValue(RunArgument),
                    context.ParseResult.GetValue(StepsOption),
                    context.ParseResult.GetValue(ByOption),
                    context.ParseResult.GetValue(TopOption),
                    context.Json,
                    context.ParseResult.GetValue(MarkdownOption),
                    cancellationToken),
            JsonAnswerOfReport);

        return command;
    }
}

/// <summary>Wires <c>DssHarness analyze-orchestrator-report</c>.</summary>
internal static class AnalyzeOrchestratorReportCommand
{
    internal const string Name = FlowService.AnalyzeReportCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run whose report is analysed.");

    private static readonly Option<bool> MarkdownOption = new("--markdown")
    {
        Description = "Answer as Markdown, for a pull request, a ticket or the clipboard.",
    };

    /// <summary>Its --json, which an analyse that stops before it analyses anything answers with its analysis's shape for, holding nothing.</summary>
    private static readonly JsonAnswer JsonAnswerOfAnalysis = new(OrchestrationArguments.Json, (_, exitCode, summary, _, _) => FlowReports.AnalysisStopped(exitCode, summary));

    internal static Command Create()
    {
        var command = new Command(Name, "Have one agent read a run's deterministic report and bring its pain points - run only where a person calls for it, never by a run, a session's end or a view. The analyst is the tool's own: it only reads, narrowed to the run's records, its answer held by the structured-output gate in its own conversation to the schema the tool ships and to the report's own values (a citation or a step the report does not hold, or a number of its own - outside an id the report or a citation holds - in the summary, a title, a cause, an impact or a thing noted, an impact's figures being placeholders of its citations that the tool writes with the report's unit, is asked again for, then refused; the recommendation states the values it proposes and is not read), ordered by what each point cost, with the change to make. What a run of the analyst leaves - the report it read, which its hash names, the analysis or why it was refused, with what it cost - is kept under the run's analysis/ and named on every exit; what it costs is the person's, never the run's. Refused (12) where tierConfig names no 'reporting' tier for the analyst to run on.");
        command.Arguments.Add(RunArgument);
        command.Options.Add(MarkdownOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .AnalyzeReportAsync(
                    context.Directory,
                    context.ParseResult.GetRequiredValue(RunArgument),
                    context.Json,
                    context.ParseResult.GetValue(MarkdownOption),
                    cancellationToken),
            JsonAnswerOfAnalysis);

        return command;
    }
}

/// <summary>Wires <c>DssHarness ask-orchestrator</c>.</summary>
internal static class AskOrchestratorCommand
{
    internal const string Name = FlowService.AskCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run to ask about.");

    private static readonly Argument<string> QuestionArgument = new("question")
    {
        Description = "The question, in the person's words, answered from the run's records by its reporter.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "A person's question about a run, answered from its records by the workflow's reporter over the engine's facts. Reads only, as ask-orchestrator-status does; where no model can answer - no reporter named, no key, no Claude Code, a limit, a failure - the command is refused, naming why.");
        command.Arguments.Add(RunArgument);
        command.Arguments.Add(QuestionArgument);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .AskAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.ParseResult.GetRequiredValue(QuestionArgument), context.Json, cancellationToken),
            FlowCommands.AskAnswer);

        return command;
    }
}
