using System.CommandLine;
using DssHarness.Core.Configuration;
using DssHarness.Core.Runners;
using DssHarness.Core.SetUps;

namespace DssHarness.Cli.Commands;

/// <summary>Wires <c>DssHarness up</c>.</summary>
internal static class UpCommand
{
    internal const string Name = SetUpService.UpCommand;

    internal static Command Create() => SetUpCommand.Create(
        Name,
        SetUpDirection.Up,
        "Bring a set-up up on this machine: run the 'up' commands config.json declares for it under setUp, in turn, each at the root of the tree or at its own workingDirectory.");
}

/// <summary>Wires <c>DssHarness down</c>.</summary>
internal static class DownCommand
{
    internal const string Name = SetUpService.DownCommand;

    internal static Command Create() => SetUpCommand.Create(
        Name,
        SetUpDirection.Down,
        "Bring a set-up down on this machine: run the 'down' commands config.json declares for it under setUp, in turn, each at the root of the tree or at its own workingDirectory.");
}

/// <summary>What <c>up</c> and <c>down</c> share: one argument, <c>--input</c>, <c>--json</c>, and the service that runs the commands.</summary>
internal static class SetUpCommand
{
    internal static Command Create(string commandName, SetUpDirection direction, string description)
    {
        var name = new Argument<string>("name")
        {
            Description = "The set-up, as config.json names it under setUp.",
        };

        var input = new Option<string[]>(CommandLineInputs.Option)
        {
            Description = "Give one of the set-up's inputs a value: --input name=value, once per input, over the input's default. Bring it down with the values it was brought up with.",
        };

        var json = new Option<bool>("--json")
        {
            Description = "Write each command that ran - its words as a list, its exit code (null where it was stopped before it exited) and how long it took - and the words of each not run, as JSON, on every exit: where the commands stopped, or a line of up's or down's could not be told or a process slot of theirs given back, after the code and the line that say why.",
        };

        var command = new Command(commandName, description);

        command.Arguments.Add(name);
        command.Options.Add(input);
        command.Options.Add(json);
        GlobalOptions.AddTo(command);

        CommandRunner.Wire(command, async (context, cancellationToken) =>
        {
            var inputs = CommandLineInputs.Parse(context.ParseResult.GetValue(input) ?? []);
            var report = await context.Get<ISetUpService>()
                .RunAsync(context.Directory, direction, context.ParseResult.GetValue(name)!, inputs, cancellationToken)
                .ConfigureAwait(false);

            return SetUpReports.Render(report, context.Json);
        }, new JsonAnswer(json, (_, exitCode, summary, _, _) => SetUpReports.Stopped(exitCode, summary, direction)));

        return command;
    }
}
