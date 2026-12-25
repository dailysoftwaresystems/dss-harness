using System.CommandLine;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness answer-orchestrator</c>.</summary>
internal static class AnswerOrchestratorCommand
{
    internal const string Name = FlowService.AnswerCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run whose question is answered.");

    private static readonly Argument<string?> AnswerArgument = new("answer")
    {
        Description = "The answer, spelled as the question's options spell them; left out, the text is your own idea, which every question takes.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string?> QuestionOption = new("--question")
    {
        HelpName = "ID",
        Description = "The id of the question the answer answers - left out, the one the run has open, which the command shows; with several open, leaving it out is a usage error that lists them.",
    };

    private static readonly Option<bool> AgainOption = new("--again")
    {
        Description = "Change the last answer a person gave the run - the one set the command shows - within the minutes its workflow names and once; where the run has begun the scope its plan updates are planned in, the change raises the workflow's planning step and the run is held while it plans, or waits behind an update under way.",
    };

    private static readonly Option<string?> TextOption = new("--text")
    {
        Description = "The text an answer that takes one is given; with no answer, your own idea in your own words: the run's advisor - of a disagreement with a work item, the step that plans an update - weighs it against the code and the run's record, and the run goes on by the answer that carries it out, or asks again saying why it does not hold.",
    };

    private static readonly Option<string?> TextFileOption = new("--text-file")
    {
        HelpName = "path",
        Description = "A file holding the text an answer that takes one is given, or your own idea, read relative to --directory.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "Answer a question of a run and go on with it; given to the engine where one is running the run, which takes it while the question is open. A question is answered recommended: one still owing its recommendation, which no advisor seeks between sessions, is refused there, abort taken, for resume-orchestrator seeks it first. A session of its own is refused when the command runs inside a session or group a step of any run of the repository left running, which the next command from outside ends.");
        command.Arguments.Add(RunArgument);
        command.Arguments.Add(AnswerArgument);
        command.Options.Add(QuestionOption);
        command.Options.Add(AgainOption);
        command.Options.Add(TextOption);
        command.Options.Add(TextFileOption);
        command.Options.Add(OrchestrationArguments.Json);
        OutputLogsOption.AddTo(command);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, run, cancellationToken) => FlowCommands.SessionAsync(
                context,
                Name,
                (interrupts, token) => context.Get<IFlowService>().AnswerAsync(
                    context.Directory,
                    context.ParseResult.GetRequiredValue(RunArgument),
                    context.ParseResult.GetValue(AnswerArgument),
                    context.ParseResult.GetValue(QuestionOption),
                    context.ParseResult.GetValue(TextOption),
                    context.ParseResult.GetValue(TextFileOption),
                    context.ParseResult.GetValue(AgainOption),
                    context.Json,
                    interrupts,
                    token),
                cancellationToken),
            beginsRun: run => true,
            FlowCommands.Answer,
            outputLogs: true);

        return command;
    }
}

/// <summary>Wires <c>DssHarness amend-orchestrator-request</c>.</summary>
internal static class AmendOrchestratorRequestCommand
{
    internal const string Name = FlowService.AmendCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run whose request is amended.");

    private static readonly Argument<string?> TextArgument = new("text")
    {
        Description = "The amendment, in the person's words: it adds to the request, corrects it or narrows it. The request as it was given is never rewritten - the amendment is read with it.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string?> FileOption = new("--file")
    {
        HelpName = "path",
        Description = "A file holding the amendment, read relative to --directory, in the place of the text argument.",
    };

    private static readonly Option<string?> ItemOption = new("--item")
    {
        HelpName = "name",
        Description = "The one work item you disagree with: its whole name, or its instance as the status spells it where two have one name. The text is then the way you would have it done, which is judged against the code before anything is planned; where it does not hold, the item goes on as it is and the run asks you, saying why. Without it, the amendment is said of the whole request.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "Amend the request a run was started with: handed to the engine where one is running the run, else recorded as a plan update that the next session takes first. Starts nothing.");
        command.Arguments.Add(RunArgument);
        command.Arguments.Add(TextArgument);
        command.Options.Add(FileOption);
        command.Options.Add(ItemOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .AmendAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.ParseResult.GetValue(TextArgument), context.ParseResult.GetValue(FileOption), context.Json, context.ParseResult.GetValue(ItemOption), cancellationToken),
            FlowCommands.Answer);

        return command;
    }
}
