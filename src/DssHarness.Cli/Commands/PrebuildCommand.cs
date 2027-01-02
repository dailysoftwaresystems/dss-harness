using System.CommandLine;
using DssHarness.Core.Packages;
using DssHarness.Core.Results;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness prebuild</c>.</summary>
internal static class PrebuildCommand
{
    internal const string Name = PackageLook.CommandName;

    private static readonly Option<bool> DryRunOption = new("--dry-run")
    {
        Description = "Say how each project's packages stand here, and the command that would install them, and change nothing. Required: prebuild installs nothing yet.",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write how each project's packages stand, as JSON.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Say of each project whether the packages it needs are installed here, due, or cannot be installed and why: npm, pnpm, Yarn and .NET, told by the project's own files.");

        command.Options.Add(DryRunOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            if (!context.ParseResult.GetValue(DryRunOption))
            {
                return CommandOutcome.Usage($"{Name} installs nothing yet: give it --dry-run, which says how each project's packages stand");
            }

            var report = await context.Get<IPackageLook>().LookAsync(context.Directory, cancellationToken).ConfigureAwait(false);

            return PrebuildReports.Render(report, context.Json);
        }, new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => PrebuildReports.Stopped(exitCode, summary)));

        return command;
    }
}
