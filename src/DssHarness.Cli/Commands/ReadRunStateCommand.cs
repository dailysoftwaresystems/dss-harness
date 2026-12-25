using System.CommandLine;
using DssHarness.Core.Runs;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness read-run-state</c>.</summary>
internal static class ReadRunStateCommand
{
    internal const string Name = RunStateService.CommandName;

    private static readonly Argument<string> RunArgument = new("run")
    {
        Description = "The run to read, as the line its command began with names it: run 20261022-035935-e6571255.",
    };

    private static readonly Option<string[]> LegsOption = new("--legs")
    {
        Description = "The legs to tell of, separated by commas or spaces; every one the run tells of where none is given.",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> HostsOption = new("--hosts")
    {
        Description = "Ask each host that ran a leg of its own run of it too, over ssh or in WSL: that leg's phases, tests and last lines as the host keeps them; with --raw log, read the log there.",
    };

    private static readonly Option<string?> RawOption = new("--raw")
    {
        Description = "Read a record as it was written instead: run, the run's own record run.jsonl; log, the log of the phase --phase names; or affected, the tests each leg chose for the changes it was given - each test, the changed member that brought it and the way between. The answer says where to read on from.",
    };

    private static readonly Option<string?> PhaseOption = new("--phase")
    {
        Description = "With --raw log, the phase whose log is read: <leg>/<phase>, as native/test.",
    };

    private static readonly Option<string?> FromOption = new("--from")
    {
        Description = "With --raw, where to read on from: the 'next' an earlier reading of the same record answered. The record's start where it is not given.",
    };

    private static readonly Option<int?> LinesOption = new("--lines")
    {
        Description = "With --raw, the most lines to read; every one there is where it is not given.",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the answer as JSON: the run's state under 'run', or under 'raw' the lines read, their file and where to read on from.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Read what a build, test, run or check-mutations run is doing, or what it came to, while it runs and after: each leg's state and verdict, its tests passed, failed, skipped and in all, the tests running now and for how long, and the last line each running or failed phase printed. What is not known is said with why. Typed in the tree that ran it; it changes nothing, and exits 0 whatever the run came to.");

        command.Arguments.Add(RunArgument);
        command.Options.Add(LegsOption);
        command.Options.Add(HostsOption);
        command.Options.Add(RawOption);
        command.Options.Add(PhaseOption);
        command.Options.Add(FromOption);
        command.Options.Add(LinesOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(
            command,
            (context, cancellationToken) => context.Get<RunStateService>().ReadAsync(
                new RunStateRequest(context.Directory, context.ParseResult.GetRequiredValue(RunArgument))
                {
                    Legs = context.ParseResult.GetResult(LegsOption) is null ? null : NamesIn(context.ParseResult.GetValue(LegsOption)!),
                    Hosts = context.ParseResult.GetValue(HostsOption),
                    Raw = context.ParseResult.GetValue(RawOption),
                    Phase = context.ParseResult.GetValue(PhaseOption),
                    From = context.ParseResult.GetValue(FromOption),
                    Lines = context.ParseResult.GetValue(LinesOption),
                    Json = context.Json,
                },
                cancellationToken),
            new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => RunStateReports.Document(exitCode, summary)));

        return command;
    }

    /// <summary>The names a value of <c>--legs</c> holds, each once.</summary>
    private static IReadOnlyList<string> NamesIn(string[] values)
        => [.. values.SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.Ordinal)];
}
