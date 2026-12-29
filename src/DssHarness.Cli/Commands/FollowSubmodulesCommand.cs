using System.CommandLine;
using DssHarness.Core.Orchestration;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness follow-submodules</c>.</summary>
internal static class FollowSubmodulesCommand
{
    internal const string Name = FollowSubmodulesService.CommandName;

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Record, on the branch checked out, the commit each submodule's pull request was merged as where a squash or a rebase made it another one, and push the branch.");

        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, (context, cancellationToken) => context.Get<IFollowSubmodulesService>().FollowAsync(context.Directory, cancellationToken));

        return command;
    }
}
