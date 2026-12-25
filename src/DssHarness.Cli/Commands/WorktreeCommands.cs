using System.CommandLine;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness create-worktree</c>.</summary>
internal static class CreateWorktreeCommand
{
    internal const string Name = WorktreeService.CreateCommand;

    private static readonly Argument<string?> NameArgument = new("name")
    {
        Description = "Worktree name: lowercase letters and digits joined by hyphens; as long as the path budget of the tree it makes allows, or at most worktrees.maxNameLength characters where that is set.",
        Arity = ArgumentArity.ZeroOrOne,
    };

    private static readonly Option<bool> RandomOption = new("--random")
    {
        Description = "Generate the name instead of supplying one; the chosen name is reported.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            $"Create a worktree under worktrees.root: {WorktreeSettings.SeededRoot} in a configuration init writes, {WorktreeSettings.DefaultRoot} where it names none.");
        command.Arguments.Add(NameArgument);
        command.Options.Add(RandomOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var result = await context.Get<IWorktreeService>()
                .CreateAsync(
                    context.Directory,
                    context.ParseResult.GetValue(NameArgument),
                    context.ParseResult.GetValue(RandomOption),
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Outcome;
        });

        return command;
    }
}

/// <summary>Wires <c>DssHarness delete-worktree</c>.</summary>
internal static class DeleteWorktreeCommand
{
    internal const string Name = WorktreeService.DeleteCommand;

    private static readonly Argument<string> NameArgument = new("name")
    {
        Description = "Worktree to remove: its name, or orchestrator/agent for an orchestrator's agent's.",
    };

    private static readonly Option<bool> ForceOption = new("--force")
    {
        Description = "Delete the worktree without checking it, even when locked: uncommitted changes, commits on no branch, tag, remote-tracking ref, newest stash or other worktree's HEAD, and submodules' unpushed work are lost.",
    };

    private static readonly Option<bool> DeleteEvidenceOption = new("--delete-evidence")
    {
        Description = "Delete the configured evidence directories with the worktree. Every other check still runs.",
    };

    private static readonly Option<bool> DiscardUncommittedOption = new("--discard-uncommitted")
    {
        Description = "Delete the worktree's uncommitted changes with it, saying how many. Every other check still runs.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "Remove a worktree and everything under it, its copies on hosts, and the copies kept in each - the mutation workers in .m and those an earlier version kept in .mutations, and on this machine the leg copies in .legs and the copies hosts keep that lie in it; refuses one holding work that would be lost, a locked one, one whose evidence directories hold measurements, one a run is at work in, one with a copy in it that a sweep or a run still holds, or a live agent's, which delete-agent deletes, without --force.");
        command.Arguments.Add(NameArgument);
        command.Options.Add(ForceOption);
        command.Options.Add(DeleteEvidenceOption);
        command.Options.Add(DiscardUncommittedOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var result = await context.Get<IWorktreeService>()
                .DeleteAsync(
                    context.Directory,
                    context.ParseResult.GetRequiredValue(NameArgument),
                    context.ParseResult.GetValue(ForceOption),
                    context.ParseResult.GetValue(DeleteEvidenceOption),
                    context.ParseResult.GetValue(DiscardUncommittedOption),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return result.Outcome;
        });

        return command;
    }
}

/// <summary>Wires <c>DssHarness list-worktree</c>.</summary>
internal static class ListWorktreeCommand
{
    internal const string Name = WorktreeService.ListCommand;

    private static readonly Option<bool> HostsOption = new("--hosts")
    {
        Description = "Also ask each declared host which worktree copies it keeps beside its repositoryPath, and how large each is, set against the copies recorded here.",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Print the listing as one JSON document.",
    };

    internal static Command Create()
    {
        var command = new Command(Name, "List existing worktrees, the copies hosts keep of them, and the copies left by worktrees that are gone.");
        command.Options.Add(HostsOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var worktrees = await context.Get<IWorktreeService>()
                .ListAsync(context.Directory, cancellationToken)
                .ConfigureAwait(false);

            var copies = await context.Get<IHostCopyLister>()
                .ListAsync(context.Directory, worktrees, context.ParseResult.GetValue(HostsOption), cancellationToken)
                .ConfigureAwait(false);

            return WorktreeReports.List(worktrees, copies, context.Json);
        }, new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => WorktreeReports.Stopped(exitCode, summary)));

        return command;
    }
}
