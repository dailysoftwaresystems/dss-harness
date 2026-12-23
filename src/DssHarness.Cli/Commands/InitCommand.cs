using System.CommandLine;
using DssHarness.Core.Commands;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness init</c>. Orchestration only; the work is in the service.</summary>
internal static class InitCommand
{
    internal const string Name = InitService.CommandName;

    private static readonly Option<bool> InstallToolsOption = new("--install-tools")
    {
        Description = "Also install what each declared leg's host is missing, as install-missing-tools does. Off unless given.",
    };

    private static readonly Option<bool> UpdateWorkflowsOption = new($"--{ShippedCopiesUpdate.UpdateOption}")
    {
        Description = "Also bring each file of a shipped workflow that nobody edited to what this version ships, and put this version's beside each edited one, which stays as it is.",
    };

    private static readonly Option<bool> DryRunOption = new($"--{ShippedCopiesUpdate.DryRunOption}")
    {
        Description = $"With --{ShippedCopiesUpdate.UpdateOption}: say what it would do, and write nothing at all.",
    };

    private static readonly Option<bool> RemoveRetiredOption = new($"--{ShippedCopiesUpdate.RemoveRetiredOption}")
    {
        Description = $"With --{ShippedCopiesUpdate.UpdateOption}: also take out each file that is shipped no more, that nobody edited and no declared workflow names.",
    };

    /// <summary>Builds the command.</summary>
    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Create .harness-config in the tree it runs in - a worktree's own included - with its configuration, its runner and connection-data directories, and the ignore rules that keep the untracked ones out of git.");

        command.Options.Add(InstallToolsOption);
        command.Options.Add(UpdateWorkflowsOption);
        command.Options.Add(DryRunOption);
        command.Options.Add(RemoveRetiredOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, (context, cancellationToken) =>
            context.Get<InitService>().InitializeAsync(
                context.Directory,
                InitRequest.Of(
                    context.ParseResult.GetValue(InstallToolsOption),
                    context.ParseResult.GetValue(UpdateWorkflowsOption),
                    context.ParseResult.GetValue(DryRunOption),
                    context.ParseResult.GetValue(RemoveRetiredOption)),
                cancellationToken));

        return command;
    }
}
