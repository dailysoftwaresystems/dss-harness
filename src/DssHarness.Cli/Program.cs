using System.CommandLine;
using DssHarness.Cli;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

// Command selection and dependency wiring only. Every behaviour lives in a service
// in DssHarness.Core, which is a library precisely so that nothing can accumulate here.

// The step that places a contained child, and the one that starts it inside MXC's container,
// leave the console as they found it, unless the first is asked to make it UTF-8 for the program:
// on Windows the program each starts shares that console, and a code page set here would change
// how the program writes its output from how it writes it started as any other child.
using var consoleEncoding = args is [ContainExec.CommandName or MxcProcessContainer.CommandName, ..] ? null : ConsoleEncoding.UseUtf8();

// No word of a command line is a file of words to read: a word that begins with '@' is that word, on every command - the
// ones typed here and the ones a host's agent runs for the machine that asks alike, since both are read by this one parse.
// Read as a response file, a word handed on to a host's leg - a filter a person wrote that begins with '@', say - would
// hand the command there whatever options a file of that name held.
var parsing = new ParserConfiguration { ResponseFileTokenReplacer = null };

// Named first, for a request a host runs goes back through the same commands.
RootCommands commands = null!;
commands = new(RunInAsync);

try
{
    return await RunAsync(args, atTheTerminal: true, CancellationToken.None).ConfigureAwait(false);
}
finally
{
    // Whatever the command came to, what it told every other process of its launches ends with it.
    DssHarnessHost.ProcessEnds();
}

async Task<int> RunAsync(string[] arguments, bool atTheTerminal, CancellationToken cancellationToken)
{
    var parseResult = commands.For(arguments).Parse(arguments, parsing);

    // A command line the parser refused reaches no command's action: it is answered as a usage error, with its
    // command's document where --json asked for it.
    if (parseResult.Errors.Count > 0)
    {
        return await CommandRunner.UnparsedAsync(parseResult).ConfigureAwait(false);
    }

    // No clock of the parser's own ends a command after Ctrl+C: the first interrupt cancels it and it ends once its work
    // has stopped, the second is the system's hard stop - and a run's session and a side-task count their own.
    string[] commandLine = [parseResult.CommandResult.Command.Name, .. parseResult.Tokens.Select(token => token.Value)];

    return await CommandInterrupts.InvokeAsync(parseResult, commandLine, atTheTerminal, Console.Error, cancellationToken).ConfigureAwait(false);
}

// A command acts on the current directory when it is given no --directory, so a host runs a request
// in its copy of the repository by starting there, without its arguments being rewritten - and with what
// the machine that asked says of it beside them: the run it is a leg of, the drive its WSL disk grows on.
Task<int> RunInAsync(string directory, string[] arguments, Dispatch dispatch, CancellationToken cancellationToken)
{
    Directory.SetCurrentDirectory(directory);
    CommandRunner.Serve(CommandOrigin.Served(dispatch));
    return RunAsync(arguments, atTheTerminal: false, cancellationToken);
}
