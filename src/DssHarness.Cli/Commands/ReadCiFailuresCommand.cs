using System.CommandLine;
using DssHarness.Core.Ci;
using DssHarness.Core.Results;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness read-ci-failures</c>.</summary>
internal static class ReadCiFailuresCommand
{
    internal const string Name = CiFailuresService.CommandName;

    private static readonly Option<string?> CommitOption = new("--commit")
    {
        Description = "Read the checks of this commit, by any name git gives it, instead of the one checked out.",
    };

    private static readonly Option<long?> RunOption = new("--run")
    {
        Description = "Read the jobs of this one workflow run, by the forge's number, instead of every check of a commit.",
    };

    private static readonly Option<string?> ItemOption = new("--item")
    {
        Description = "Read one failure whole, by the name an earlier reading in this tree gave it: 162022028868/f1. Asks the forge nothing.",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Write the answer as JSON: how the checks stand, each failure once with the jobs it is in, and each red job with its log's path.",
    };

    internal static Command Create()
    {
        var command = new Command(
            Name,
            "Read what a commit's red CI checks failed by, as they stand now: each failed test once, with its message, its place and the jobs it failed in; a job no test of which failed by its errors, or what its failed step printed. Each red job's log is kept whole in the tree. Reads the forge only; it never re-runs or pushes.");

        command.Options.Add(CommitOption);
        command.Options.Add(RunOption);
        command.Options.Add(ItemOption);
        command.Options.Add(JsonOption);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var arguments = context.ParseResult;
            var request = new CiFailuresRequest(context.Directory)
            {
                Commit = arguments.GetValue(CommitOption),
                Run = arguments.GetValue(RunOption),
                Item = arguments.GetValue(ItemOption),
            };
            string[] given = [.. new (string Name, bool Given)[] { (CommitOption.Name, request.Commit is not null), (RunOption.Name, request.Run is not null), (ItemOption.Name, request.Item is not null) }.Where(one => one.Given).Select(one => one.Name)];

            if (given.Length > 1)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{string.Join(" and ", given)} cannot be combined: {CommitOption.Name} reads a commit's checks, {RunOption.Name} one run's, and {ItemOption.Name} one failure an earlier reading kept.");
            }

            var service = context.Get<CiFailuresService>();

            return request.Item is null
                ? CiFailuresReports.Render(await service.ReadAsync(request, cancellationToken).ConfigureAwait(false), context.Json)
                : CiFailuresReports.Render(await service.ReadItemAsync(request, cancellationToken).ConfigureAwait(false), context.Json);
        }, new JsonAnswer(JsonOption, (_, exitCode, summary, _, _) => CiFailuresReports.Stopped(exitCode, summary)));

        return command;
    }
}
