using System.CommandLine;
using DssHarness.Core.Execution;
using DssHarness.Core.Space;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness free-disk</c>.</summary>
internal static class FreeDiskCommands
{
    internal const string Name = FreeDiskService.CommandName;

    private static readonly Argument<string[]> FoldersArgument = new("folder")
    {
        Description = "Folders to look for repositories below, beside those this tool ran in on this machine; no other place of the disk is looked at.",
        Arity = ArgumentArity.ZeroOrMore,
    };

    private static readonly Option<string[]> MachinesOption = new("--machines")
    {
        Description = $"Look at other machines beside this one, side by side: '{SpaceMachines.All}' for every host the repositories found declare, or their names, parted by commas, as 'ssh vps' and 'wsl Ubuntu'. '{SpaceMachines.Here}', the default, is this machine alone.",
        CustomParser = result => [.. result.Tokens.SelectMany(token => token.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Where(name => name != SpaceMachines.Here)],
    };

    private static readonly Option<string?> CopiesOption = new(SpaceMachines.CopiesOption)
    {
        Description = "What another machine's free-disk tells this one of the copies it keeps.",
        Hidden = true,
    };

    private static readonly Option<string?> UnusedOption = new(UnusedVariants.Option)
    {
        Description = "What another machine asks this one to take away: builds of variants its settings name no more.",
        Hidden = true,
    };

    private static readonly Option<int> OlderThanOption = new("--older-than")
    {
        Description = "Recommend only what was not used for this many days (0 or more).",
        DefaultValueFactory = _ => FreeDiskService.DefaultUnusedDays,
    };

    private static readonly Option<string[]> KeepOption = new("--keep")
    {
        Description = "Mark a repository, by its main checkout, as one you keep: what it holds is listed with its size and never recommended.",
    };

    private static readonly Option<string[]> UnkeepOption = new("--unkeep")
    {
        Description = "Mark a repository, by its main checkout, as one you do not keep: what is old of it is recommended.",
    };

    private static readonly Option<string?> ListingOption = new("--listing")
    {
        Description = "The listing --delete chooses from, as --json named it: made on this machine less than a day before.",
    };

    private static readonly Option<string[]> DeleteOption = new("--delete")
    {
        Description = "Delete these items of the listing, each by its id in it, and nothing else; each is looked at again right before it goes.",
        AllowMultipleArgumentsPerToken = true,
        CustomParser = result => [.. result.Tokens.SelectMany(token => token.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))],
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the listing, or what the deletion came to, as JSON, and ask nothing.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "List what this machine's repositories hold that can go - old runs, builds, copies, worktrees, ended orchestrators, caches - each with its size, its last use and whether it is recommended, and, at a terminal, delete what you choose.")
        {
            FoldersArgument,
            MachinesOption,
            OlderThanOption,
            CopiesOption,
            UnusedOption,
            KeepOption,
            UnkeepOption,
            ListingOption,
            DeleteOption,
            JsonOption,
        };

        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) =>
            {
                var arguments = context.ParseResult;

                return context.Get<FreeDiskCommand>().RunAsync(
                    new FreeDiskCall(
                        [.. (arguments.GetValue(FoldersArgument) ?? []).Select(folder => Path.GetFullPath(folder, context.Directory))],
                        arguments.GetValue(OlderThanOption),
                        [.. (arguments.GetValue(KeepOption) ?? []).Select(root => Path.GetFullPath(root, context.Directory))],
                        [.. (arguments.GetValue(UnkeepOption) ?? []).Select(root => Path.GetFullPath(root, context.Directory))],
                        arguments.GetValue(ListingOption),
                        arguments.GetValue(DeleteOption) ?? [],
                        context.Json,
                        context.Json || Console.IsInputRedirected || Console.IsOutputRedirected ? null : TerminalLines.OfThisProcess().Next)
                    {
                        Machines = arguments.GetValue(MachinesOption) ?? [],
                        Copies = arguments.GetValue(CopiesOption),
                        Unused = arguments.GetValue(UnusedOption),
                    },
                    cancellationToken);
            },
            new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => FreeDiskCommand.Stopped(exitCode, summary)));

        return command;
    }
}
