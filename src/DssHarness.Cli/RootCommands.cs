using System.Collections.Concurrent;
using System.CommandLine;
using DssHarness.Cli.Commands;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Cli;

/// <summary>
/// Every command of the tool by its name, in the order the root's <c>--help</c> lists them, and the root a command line is parsed
/// by: with the one command it names first and no other made, for most of what a short command costs is the making of what it
/// does not use; with all of them where it names none, as <c>--help</c> and a word that is no command do.
/// </summary>
/// <param name="run">Runs a request a host is asked, in the host's copy of the repository, back through the one parse.</param>
internal sealed class RootCommands(Func<string, string[], Dispatch, CancellationToken, Task<int>> run)
{
    private readonly (string Name, Func<Command> Create)[] _commands =
    [
        (InitCommand.Name, () => InitCommand.Create()),
        (VerifyGitCommand.Name, () => VerifyGitCommand.Create()),
        (CheckCommand.Name, () => CheckCommand.Create()),
        (QueueCommand.Name, () => QueueCommand.Create()),
        (CreateWorktreeCommand.Name, () => CreateWorktreeCommand.Create()),
        (DeleteWorktreeCommand.Name, () => DeleteWorktreeCommand.Create()),
        (ListWorktreeCommand.Name, () => ListWorktreeCommand.Create()),
        (CreateOrchestratorCommand.Name, () => CreateOrchestratorCommand.Create()),
        (DeleteOrchestratorCommand.Name, () => DeleteOrchestratorCommand.Create()),
        (ListOrchestratorCommand.Name, () => ListOrchestratorCommand.Create()),
        (ListAgentProviderCommand.Name, () => ListAgentProviderCommand.Create()),
        (RunOrchestratorCommand.Name, () => RunOrchestratorCommand.Create()),
        (ResumeOrchestratorCommand.Name, () => ResumeOrchestratorCommand.Create()),
        (AnswerOrchestratorCommand.Name, () => AnswerOrchestratorCommand.Create()),
        (AmendOrchestratorRequestCommand.Name, () => AmendOrchestratorRequestCommand.Create()),
        (NoteAgentCommand.Name, () => NoteAgentCommand.Create()),
        (PauseOrchestratorCommand.Name, () => PauseOrchestratorCommand.Create()),
        (StopOrchestratorCommand.Name, () => StopOrchestratorCommand.Create()),
        (AskOrchestratorStatusCommand.Name, () => AskOrchestratorStatusCommand.Create()),
        (AskOrchestratorCommand.Name, () => AskOrchestratorCommand.Create()),
        (ReadOrchestratorReportCommand.Name, () => ReadOrchestratorReportCommand.Create()),
        (ReadOrchestratorStateCommand.Name, () => ReadOrchestratorStateCommand.Create()),
        (AnalyzeOrchestratorReportCommand.Name, () => AnalyzeOrchestratorReportCommand.Create()),
        (RunSideTaskCommand.Name, () => RunSideTaskCommand.Create()),
        (ListSideTasksCommand.Name, () => ListSideTasksCommand.Create()),
        (CreateAgentCommand.Name, () => CreateAgentCommand.Create()),
        (SeedAgentCommand.Name, () => SeedAgentCommand.Create()),
        (RefreshAgentCommand.Name, () => RefreshAgentCommand.Create()),
        (RebaseAgentCommand.Name, () => RebaseAgentCommand.Create()),
        (FoldAgentCommand.Name, () => FoldAgentCommand.Create()),
        (DeleteAgentCommand.Name, () => DeleteAgentCommand.Create()),
        (ValidateWorkflowCommand.Name, () => ValidateWorkflowCommand.Create()),
        (WorkflowCacheCommands.Name, () => WorkflowCacheCommands.Create()),
        (ExportWorkflowCommand.Name, () => ExportWorkflowCommand.Create()),
        (WriteAnchorCommand.Name, () => WriteAnchorCommand.Create()),
        (SetAnchorCommand.Name, () => SetAnchorCommand.Create()),
        (ReadAnchorCommand.Name, () => ReadAnchorCommand.Create()),
        (ReadAnchorsCommand.Name, () => ReadAnchorsCommand.Create()),
        (CheckAnchorBalanceCommand.Name, () => CheckAnchorBalanceCommand.Create()),
        (CheckAnchorArmsCommand.Name, () => CheckAnchorArmsCommand.Create()),
        (CheckAnchorCitationsCommand.Name, () => CheckAnchorCitationsCommand.Create()),
        (CheckRootLitterCommand.Name, () => CheckRootLitterCommand.Create()),
        (FixLineEndingsCommand.Name, () => FixLineEndingsCommand.Create()),
        (CheckCiLegsCommand.Name, () => CheckCiLegsCommand.Create()),
        (ReadCiFailuresCommand.Name, () => ReadCiFailuresCommand.Create()),
        (FollowSubmodulesCommand.Name, () => FollowSubmodulesCommand.Create()),
        (LegsCommand.Name, () => LegsCommand.Create()),
        (InstallMissingToolsCommand.Name, () => InstallMissingToolsCommand.Create()),
        (PrebuildCommand.Name, () => PrebuildCommand.Create()),
        (UpdateToolCommand.Name, () => UpdateToolCommand.Create()),
        (SyncCommand.Name, () => SyncCommand.Create()),
        (BuildCommand.Name, () => BuildCommand.Create()),
        (TestCommand.Name, () => TestCommand.Create()),
        (RunCommand.Name, () => RunCommand.Create()),
        (CheckMutationsCommand.Name, () => CheckMutationsCommand.Create()),
        (ProveAffectedTestsCommand.Name, () => ProveAffectedTestsCommand.Create()),
        (StopRunCommand.Name, () => StopRunCommand.Create()),
        (ReadRunStateCommand.Name, () => ReadRunStateCommand.Create()),
        (QueryCodebaseGraphCommand.Name, () => QueryCodebaseGraphCommand.Create()),
        (CleanCommand.Name, () => CleanCommand.Create()),
        (FreeDiskCommands.Name, () => FreeDiskCommands.Create()),
        (UpCommand.Name, () => UpCommand.Create()),
        (DownCommand.Name, () => DownCommand.Create()),
        (HostExecCommand.Name, () => HostExecCommand.Create()),
        (HelpCommand.Name, () => HelpCommand.Create()),

        // Served on a host for the machine syncing to it, and never typed: every operation it performs is
        // one the machine asking already decided on.
        (SyncServeCommand.Name, () => SyncServeCommand.Create()),

        // Served on a host, for the DssHarness on the machine that reaches it. A run request goes back
        // through this same parser, in the host's copy of the repository, which is why it is wired here.
        (HostAgentProtocol.CommandName, () => HostAgentCommand.Create(run)),

        // Started by a host agent asked to hold its machine awake between commands, detached, and never typed.
        (HoldAwakeService.CommandName, () => HostHoldCommand.Create()),
        (HostAgentProtocol.KeeperCommandName, () => HostKeeperCommand.Create(run)),

        // Started by the process runner itself, as the step that places a contained child, and never typed.
        (ContainExec.CommandName, () => ContainExecCommand.Create()),

        // Started by the contained step in an isolated child's place on Windows, and never typed.
        (MxcProcessContainer.CommandName, () => IsolateExecCommand.Create()),

        // Started by the codebase graph to read a language by a library the tool's own process does not load, and never typed.
        (CodeGraphReadingChildren.CommandName, () => GraphReadCommand.Create()),
    ];

    /// <summary>Each root made, by the place of its one command, or by <see cref="Every"/> or <see cref="NoneOf"/>: a host's agent parses many requests in one process.</summary>
    private readonly ConcurrentDictionary<int, RootCommand> _roots = [];

    private const int Every = -1;

    private const int NoneOf = -2;

    /// <summary>The root <paramref name="arguments"/> are parsed by.</summary>
    /// <param name="arguments">The command line.</param>
    internal RootCommand For(string[] arguments)
    {
        // The version is the root's own to answer, and no command's.
        var named = arguments is ["--version"] ? NoneOf : Array.FindIndex(_commands, command => arguments is [var first, ..] && first == command.Name);

        return _roots.GetOrAdd(named, Made);
    }

    private RootCommand Made(int named)
    {
        var root = new RootCommand(
            $"{ToolPackage.Id} - cross-platform repository harness. Run '{ToolPackage.Command} help' for reference material.");

        foreach (var (name, create) in named switch { Every => _commands, NoneOf => [], _ => [_commands[named]] })
        {
            var command = create();

            // Listed under another name, it would be found by '--help' and be no command where it is typed.
            root.Subcommands.Add(command.Name == name ? command : throw new InvalidOperationException($"The command '{command.Name}' is listed as '{name}'."));
        }

        return root;
    }
}
