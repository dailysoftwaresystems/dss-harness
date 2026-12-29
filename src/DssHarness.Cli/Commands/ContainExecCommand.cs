using System.CommandLine;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Cli.Commands;

/// <summary>
/// Wires the hidden <c>DssHarness contain-exec</c>: the step in starting a process that puts it
/// where it is contained first. Hidden because nobody types it - the process runner starts it as
/// the one way it has of placing a contained child, and no host is ever asked to run it.
/// </summary>
internal static class ContainExecCommand
{
    /// <summary>Builds the command.</summary>
    internal static Command Create()
    {
        var command = new Command(
            ContainExec.CommandName,
            "Join the container asked for, then become, or start and wait for, the program after '--'.")
        {
            Hidden = true,
        };

        var job = new Option<string>(ContainExec.JobOption)
        {
            Description = "The Windows job object to join, named by the process runner that made it.",
            HelpName = "name",
        };
        var counted = new Option<string>(ContainExec.CountedOption)
        {
            Description = "The Windows job object the program is counted in beside it, named by the process runner that made it.",
            HelpName = "name",
        };
        var group = new Option<bool>(ContainExec.GroupOption)
        {
            Description = "Start the program in a process group of its own, apart from the terminal.",
        };
        var ignoring = new Option<bool>(ContainExec.IgnoringOption)
        {
            Description = "Start the program at its starter's terminal, ignoring an interruption typed there, on Linux and macOS.",
        };
        var scope = new Option<bool>(ContainExec.ScopeOption)
        {
            Description = "Become the program inside Landlock's scope of abstract sockets and signals, on Linux.",
        };
        var utf8 = new Option<bool>(ContainExec.Utf8Option)
        {
            Description = "Make the console the program is started in UTF-8, on Windows.",
        };
        var diagnostics = new Option<string>(ContainExec.DiagnosticsOption)
        {
            Description = "The value of DOTNET_EnableDiagnostics the program is started with, on Linux and macOS; none where not given.",
            HelpName = "value",
        };
        var status = new Option<string>(ContainExec.StatusOption)
        {
            Description = "The channel the process runner reads whether the program started from.",
            HelpName = "channel",
        };
        var starter = new Option<int?>(ContainExec.StarterOption)
        {
            Description = "The id of the process runner that started the step, which listens on the channel for as long as it lives.",
            HelpName = "pid",
        };

        command.Options.Add(job);
        command.Options.Add(counted);
        command.Options.Add(group);
        command.Options.Add(ignoring);
        command.Options.Add(scope);
        command.Options.Add(utf8);
        command.Options.Add(diagnostics);
        command.Options.Add(status);
        command.Options.Add(starter);

        // The program and its arguments are everything after '--', handed on as they are given:
        // this command owns no word of theirs.
        command.TreatUnmatchedTokensAsErrors = false;

        command.SetAction(parseResult =>
        {
            var tokens = parseResult.UnmatchedTokens;

            if (tokens.Count == 0)
            {
                Console.Error.WriteLine("contain-exec was given no program after '--'.");
                return Task.FromResult(HarnessExit.UsageError);
            }

            // A refusal of its own command line is said in the error stream and nowhere else: the
            // streams it was given belong to the program it starts.
            return Task.FromResult(ContainExec.Run(
                parseResult.GetValue(job),
                parseResult.GetValue(counted),
                parseResult.GetValue(group),
                parseResult.GetValue(ignoring),
                parseResult.GetValue(scope),
                parseResult.GetValue(utf8),
                parseResult.GetValue(diagnostics),
                parseResult.GetValue(status),
                parseResult.GetValue(starter),
                tokens[0],
                tokens.Skip(1).ToArray(),
                Console.Error));
        });

        return command;
    }
}
