using System.CommandLine;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness export-workflow</c>.</summary>
internal static class ExportWorkflowCommand
{
    internal const string Name = WorkflowExportService.CommandName;

    // Optional on the line, for --from names the workflow it vendors; Core refuses a line that names none, or one beside --from.
    private static readonly Argument<string?> WorkflowArgument = new("workflow")
    {
        Description = "The workflow to export, as workflows in config.json declares it; with --shipped, the one this tool ships; none with --from.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<string> ToOption = new("--to")
    {
        Description = "The folder to export into; the workflow is written into a folder of its own under it, named as the workflow, which must not be there.",
        Required = true,
    };

    private static readonly Option<bool> ShippedOption = new("--shipped")
    {
        Description = $"Export a workflow this tool ships ({ReportText.Listed(WorkflowTemplates.ShippedWorkflows, "or")}), to make a version of your own.",
    };

    private static readonly Option<string> FromOption = new("--from")
    {
        Description = "Vendor a remote workflow into the repository, as a use names it (owner/repo/path/workflow.yml@ref): every file of its directory at its resolved commit, and a note of where it came from, written for review so a team can use it as ./",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write where the workflow went and each file as JSON.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Copy a workflow - its yml and every file it names - into a folder of its own: a declared one once it holds, the shipped one with --shipped, or a remote one vendored with --from.");

        command.Arguments.Add(WorkflowArgument);
        command.Options.Add(ToOption);
        command.Options.Add(ShippedOption);
        command.Options.Add(FromOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var arguments = context.ParseResult;
            var request = new WorkflowExportRequest(
                arguments.GetValue(WorkflowArgument),
                arguments.GetValue(ToOption)!,
                arguments.GetValue(ShippedOption),
                arguments.GetValue(FromOption));

            var export = await context.Get<IWorkflowExportService>()
                .ExportAsync(context.Directory, request, cancellationToken)
                .ConfigureAwait(false);

            return WorkflowExportReports.Render(export, context.Json);
        }, new JsonAnswer(JsonOption, (flags, exitCode, summary, _, _) => WorkflowExportReports.Stopped(exitCode, summary, flags.IsSet(ShippedOption))));

        return command;
    }
}
