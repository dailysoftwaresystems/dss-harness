using System.CommandLine;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness note-agent</c>.</summary>
internal static class NoteAgentCommand
{
    internal const string Name = FlowService.NoteCommand;

    private static readonly Argument<string> RunArgument = OrchestrationArguments.Orchestrator("The run the agent works in.");

    private static readonly Argument<string> TextArgument = new("text")
    {
        Description = "The note, in a sentence or two: a hint for the agent's work, which it reads as information. It changes nothing of the plan.",
    };

    private static readonly Option<string> ItemOption = new("--item")
    {
        HelpName = "name",
        Description = "The work item whose agent the note is for: its whole name, or its instance as the status spells it where two have one name. One no agent works on yet, and one that is over, take no note.",
        Required = true,
    };

    internal static Command Create()
    {
        var command = new Command(Name, $"Send a hint to the agent at work on one work item of a run: given between its turns, never by stopping it, or as the item's next step begins. It changes no plan: {FlowService.AmendCommand} --item does. Starts nothing.");
        command.Arguments.Add(RunArgument);
        command.Arguments.Add(TextArgument);
        command.Options.Add(ItemOption);
        command.Options.Add(OrchestrationArguments.Json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<IFlowService>()
                .NoteAsync(context.Directory, context.ParseResult.GetRequiredValue(RunArgument), context.ParseResult.GetRequiredValue(ItemOption), context.ParseResult.GetRequiredValue(TextArgument), context.Json, cancellationToken),
            FlowCommands.Answer);

        return command;
    }
}
