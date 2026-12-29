using System.CommandLine;
using DssHarness.Cli;
using DssHarness.Cli.Commands;
using DssHarness.Core.Execution;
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

var root = new RootCommand(
    $"{ToolPackage.Id} - cross-platform repository harness. Run '{ToolPackage.Command} help' for reference material.");

root.Subcommands.Add(InitCommand.Create());
root.Subcommands.Add(VerifyGitCommand.Create());
root.Subcommands.Add(QueueCommand.Create());
root.Subcommands.Add(CreateWorktreeCommand.Create());
root.Subcommands.Add(DeleteWorktreeCommand.Create());
root.Subcommands.Add(ListWorktreeCommand.Create());
root.Subcommands.Add(CreateOrchestratorCommand.Create());
root.Subcommands.Add(DeleteOrchestratorCommand.Create());
root.Subcommands.Add(ListOrchestratorCommand.Create());
root.Subcommands.Add(ListAgentProviderCommand.Create());
root.Subcommands.Add(RunOrchestratorCommand.Create());
root.Subcommands.Add(ResumeOrchestratorCommand.Create());
root.Subcommands.Add(AnswerOrchestratorCommand.Create());
root.Subcommands.Add(AmendOrchestratorRequestCommand.Create());
root.Subcommands.Add(NoteAgentCommand.Create());
root.Subcommands.Add(PauseOrchestratorCommand.Create());
root.Subcommands.Add(StopOrchestratorCommand.Create());
root.Subcommands.Add(AskOrchestratorStatusCommand.Create());
root.Subcommands.Add(AskOrchestratorCommand.Create());
root.Subcommands.Add(ReadOrchestratorReportCommand.Create());
root.Subcommands.Add(ReadOrchestratorStateCommand.Create());
root.Subcommands.Add(AnalyzeOrchestratorReportCommand.Create());
root.Subcommands.Add(RunSideTaskCommand.Create());
root.Subcommands.Add(ListSideTasksCommand.Create());
root.Subcommands.Add(CreateAgentCommand.Create());
root.Subcommands.Add(SeedAgentCommand.Create());
root.Subcommands.Add(RefreshAgentCommand.Create());
root.Subcommands.Add(RebaseAgentCommand.Create());
root.Subcommands.Add(FoldAgentCommand.Create());
root.Subcommands.Add(DeleteAgentCommand.Create());
        root.Subcommands.Add(ValidateWorkflowCommand.Create());
        root.Subcommands.Add(WorkflowCacheCommands.Create());
root.Subcommands.Add(ExportWorkflowCommand.Create());
root.Subcommands.Add(WriteAnchorCommand.Create());
root.Subcommands.Add(SetAnchorCommand.Create());
root.Subcommands.Add(ReadAnchorCommand.Create());
root.Subcommands.Add(ReadAnchorsCommand.Create());
    root.Subcommands.Add(CheckAnchorBalanceCommand.Create());
    root.Subcommands.Add(CheckAnchorArmsCommand.Create());
    root.Subcommands.Add(CheckAnchorCitationsCommand.Create());
root.Subcommands.Add(CheckRootLitterCommand.Create());
root.Subcommands.Add(FixLineEndingsCommand.Create());
root.Subcommands.Add(CheckCiLegsCommand.Create());
root.Subcommands.Add(ReadCiFailuresCommand.Create());
root.Subcommands.Add(FollowSubmodulesCommand.Create());
root.Subcommands.Add(LegsCommand.Create());
root.Subcommands.Add(InstallMissingToolsCommand.Create());
root.Subcommands.Add(UpdateToolCommand.Create());
root.Subcommands.Add(SyncCommand.Create());
root.Subcommands.Add(BuildCommand.Create());
root.Subcommands.Add(TestCommand.Create());
root.Subcommands.Add(RunCommand.Create());
root.Subcommands.Add(CheckMutationsCommand.Create());
root.Subcommands.Add(ProveAffectedTestsCommand.Create());
root.Subcommands.Add(StopRunCommand.Create());
root.Subcommands.Add(ReadRunStateCommand.Create());
root.Subcommands.Add(QueryCodebaseGraphCommand.Create());
root.Subcommands.Add(CleanCommand.Create());
root.Subcommands.Add(UpCommand.Create());
root.Subcommands.Add(DownCommand.Create());
root.Subcommands.Add(HostExecCommand.Create());
root.Subcommands.Add(HelpCommand.Create());

// Served on a host for the machine syncing to it, and never typed: every operation it performs is
// one the machine asking already decided on.
root.Subcommands.Add(SyncServeCommand.Create());

// Served on a host, for the DssHarness on the machine that reaches it. A run request goes back
// through this same parser, in the host's copy of the repository, which is why it is wired here.
root.Subcommands.Add(HostAgentCommand.Create(RunInAsync));

// Started by a host agent asked to hold its machine awake between commands, detached, and never typed.
root.Subcommands.Add(HostHoldCommand.Create());
root.Subcommands.Add(HostKeeperCommand.Create(RunInAsync));

// Started by the process runner itself, as the step that places a contained child, and never typed.
root.Subcommands.Add(ContainExecCommand.Create());

// Started by the contained step in an isolated child's place on Windows, and never typed.
root.Subcommands.Add(IsolateExecCommand.Create());

// Started by the codebase graph to read a language by a library the tool's own process does not load, and never typed.
root.Subcommands.Add(GraphReadCommand.Create());

return await RunAsync(args, atTheTerminal: true, CancellationToken.None).ConfigureAwait(false);

async Task<int> RunAsync(string[] arguments, bool atTheTerminal, CancellationToken cancellationToken)
{
    var parseResult = root.Parse(arguments, parsing);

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
