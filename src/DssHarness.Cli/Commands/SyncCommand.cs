using System.CommandLine;
using DssHarness.Core.Sync;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness sync</c>.</summary>
internal static class SyncCommand
{
    internal const string Name = SyncService.CommandName;

    private static readonly Option<string[]> LegsOption = LegSelectionOption.Create("Only the hosts these legs or leg sets run on", "every host a declared leg needs");

    private static readonly Option<bool> DryRunOption = new("--dry-run")
    {
        Description = "List what would be written and deleted, and each directory that would be renamed to the tree's spelling, change nothing, and exit as the sync would: 13 where it would refuse - a directory it did not make, without --adopt; more deleted than sync.maxDeleteFraction allows; a worktree's copy another worktree of the same name holds.",
    };

    private static readonly Option<string[]> AdoptOption = new("--adopt")
    {
        Description = "Take over these hosts' copies although the harness did not create them: --adopt vps or --adopt vps \"wsl Ubuntu\". Otherwise refused. What it would cost is reported either way.",
        AllowMultipleArgumentsPerToken = true,
        Arity = ArgumentArity.OneOrMore,
    };

    private static readonly Option<string[]> PullOption = new("--pull")
    {
        Description = "Bring these paths back from each host's copy instead of syncing to it, verified on arrival: each a file, or with a '/' at its end (on Windows a '\\' too) a directory, whose every file comes back, each named. Each is spelt plainly below the copy's root, name by name: one holding a '.', '..' or empty name, or naming the whole copy, is refused (10) before any host is asked.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> PullByHostOption = new("--pull-by-host")
    {
        Description = "Land each host's pulled files under the host's kind and name in the tree - <kind>/<name>/<path>, ssh/pi/out/x.bin or wsl/pi/out/x.bin, the name the configuration gives it - so two hosts' files of one path land apart, a wsl and an ssh host of one name too; without it a pull whose files would land on one place is refused (13). It lifts two hosts' clashes alone: a host's own two spellings of a name the file system finds as one, or a path named in another such spelling than its host lists it, stay refused (13). Only with --pull.",
    };

    private static readonly Option<string> ArtifactOption = new("--artifact")
    {
        Description = "Carry one run's kept artifacts to each host instead of syncing the tree: --artifact 20260917-100000-0a1b2c3d. What a step kept is what a later step on another host reads.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Put each host's copy of this repository in step with this tree: files whose content changed, or that can be run here and not there or the other way about, are written, files the source no longer has are deleted, and the copy is verified afterwards. The tree is read once for every host; a file that changes before it is carried refuses the sync (13), naming it. A sync, a carry or a pull that ends at one host - lost, refused or interrupted - still says what it did for the hosts before it, and leaves the hosts after it as they are. Each copy it writes is held as a run's legs hold it, before any host is written: one a run works in, or another sync writes, is refused (13), naming its holder, and nothing is changed. Each write holds the copy's place as it writes: a worktree's deletion holding it refuses the sync there (13), part way, naming the deletion - what was written before stays, and --dry-run cannot see it; on a disk with no room to record the place, where nothing holds it, the write goes on unheld, warned.");

        command.Options.Add(LegsOption);
        command.Options.Add(DryRunOption);
        command.Options.Add(AdoptOption);
        command.Options.Add(PullOption);
        command.Options.Add(PullByHostOption);
        command.Options.Add(ArtifactOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var arguments = context.ParseResult;

            var legs = arguments.GetResult(LegsOption) is { Implicit: false }
                ? arguments.GetValue(LegsOption) ?? []
                : null;

            return await context.Get<ISyncService>()
                .SyncHostsAsync(
                    context.Directory,
                    legs,
                    new SyncOptions(arguments.GetValue(DryRunOption), arguments.GetValue(AdoptOption))
                    {
                        Artifact = arguments.GetValue(ArtifactOption),
                        PullByHost = arguments.GetValue(PullByHostOption),
                    },
                    arguments.GetValue(PullOption) ?? [],
                    cancellationToken)
                .ConfigureAwait(false);
        });

        return command;
    }
}
