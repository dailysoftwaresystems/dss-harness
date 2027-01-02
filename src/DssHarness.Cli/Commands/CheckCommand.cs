using System.CommandLine;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness check</c>.</summary>
internal static class CheckCommand
{
    internal const string Name = CheckService.CommandName;

    private static readonly Argument<string?> WorkflowArgument = new("workflow")
    {
        Description = "The workflow a run would be started of, as workflows in config.json declares it. Omit for every declared one.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write what was found as one JSON document.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Say whether this repository is ready to start a run, and everything that is missing where it is not: the configuration, git's state, the workflow, its models' keys, Claude Code, the right to push, gh's sign-in. Nothing is paid, installed or changed.");

        command.Arguments.Add(WorkflowArgument);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var report = await context.Get<CheckService>()
                .CheckAsync(context.Directory, context.ParseResult.GetValue(WorkflowArgument), cancellationToken)
                .ConfigureAwait(false);

            return ReadinessReports.Render(report, context.Json);
        }, new JsonAnswer(JsonOption, (flags, exitCode, summary, _, _) => ReadinessReports.Stopped(exitCode, summary)));

        return command;
    }
}
