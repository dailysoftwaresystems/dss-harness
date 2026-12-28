using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A value a run writes into config.json.</summary>
/// <param name="What">What the file is to hold, as a line says it.</param>
/// <param name="Edit">The file's bytes with it, given them and the configuration they hold.</param>
/// <param name="Message">The commit's message.</param>
/// <param name="Answer">The answer of the step's question that writes it once what kept it from being written is put right.</param>
internal sealed record ConfigEdit(string What, Func<byte[], HarnessConfig, byte[]> Edit, string Message, string Answer);

/// <summary>What a run is writing into config.json (<see cref="OrchestratorLayout.ConfigWriteFile"/>): there from before the write until it is committed or put back.</summary>
/// <param name="Schema">The form of the file.</param>
/// <param name="What">What config.json is to hold, as a line says it.</param>
/// <param name="Message">The commit's message.</param>
/// <param name="Before">The file's bytes before the write.</param>
/// <param name="After">The bytes the run writes.</param>
/// <param name="Head">The commit the main checkout stood at before the write; null where its branch had none.</param>
internal sealed record ConfigWrite(int Schema, string What, string Message, byte[] Before, byte[] After, string? Head)
{
    /// <summary>The form this build writes and reads.</summary>
    public const int CurrentSchema = 1;
}

/// <summary>
/// The one way a run writes into config.json: that value alone, into the file as it stands, under the main tree's lock, and
/// committed alone on the run's branch - never over edits of the file nobody committed, nor beside anything staged. What it
/// writes is kept in the run first (<see cref="ConfigWrite"/>), so a run stopped between the write and the commit is settled
/// by its next step (<see cref="SettledAsync"/>); and the file is put back only where it still holds the very bytes written.
/// </summary>
/// <param name="configs">Reads the configuration.</param>
/// <param name="git">Reads the main tree's branch, status and commits.</param>
/// <param name="publisher">Commits it.</param>
/// <param name="fileSystem">Reads and writes the file.</param>
/// <param name="isolation">Decides the isolation the commit's hooks run inside.</param>
/// <param name="ledger">Keeps the commit among the run's (<see cref="FoldLedger.OwnAsync"/>).</param>
internal sealed class ConfigCommit(IConfigStore configs, IGitClient git, IGitPublisher publisher, IFileSystem fileSystem, IAgentIsolation isolation, FoldLedger ledger)
{
    private const string Relative = HarnessLayout.ConfigFileRelative;

    private readonly MainTreeCommits _commits = new(git, publisher);

    /// <summary>What it did, as a line says it; or why nothing was written, which leaves the file as it was.</summary>
    /// <param name="run">The step.</param>
    /// <param name="place">The run.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="edit">What is written.</param>
    /// <param name="cancellationToken">Stops the wait for the tree's lock, and git.</param>
    public async Task<(string? Said, string? Refused)> WrittenAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, ConfigEdit edit, CancellationToken cancellationToken)
    {
        var main = place.Repository;
        var file = context.Layout.ConfigFile;
        var what = edit.What;

        using var tree = await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

        if (place.OffItsBranch(run.Spelling, await git.GetBranchAsync(main, cancellationToken).ConfigureAwait(false), "written") is { } off)
        {
            return (null, $"config.json is to hold {what}. {off}");
        }

        var status = await git.ReadStatusAsync(main, cancellationToken).ConfigureAwait(false);

        if (status.FirstOrDefault(OfTheFile) is { } edited)
        {
            return (null, $"config.json is to hold {what}, and '{Relative}' has changes nobody committed ({edited.Line.Trim()}). Nothing was written over them: commit or undo them, then answer {edit.Answer}.");
        }

        if (Staged(status) is { } held)
        {
            return (null, $"config.json is to hold {what}, and it is committed alone, while the index holds {held}. Nothing was written: commit or unstage it, then answer {edit.Answer}.");
        }

        if ((await git.FindIgnoredAsync(main, [Relative], cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            return (null, $"config.json is to hold {what}, and git ignores '{Relative}', so no commit could take them. Nothing was written: declare them there yourself, then answer {edit.Answer}.");
        }

        using var hooks = await HooksAsync(context, main, cancellationToken).ConfigureAwait(false);

        if (hooks.Refusal($"'{run.Spelling}'") is { } unisolated)
        {
            return (null, $"config.json is to hold {what}, and {unisolated}. Nothing was written.");
        }

        var before = fileSystem.ReadAllBytes(file);
        var write = new ConfigWrite(ConfigWrite.CurrentSchema, what, edit.Message, before, edit.Edit(before, configs.Load(file)),
            await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false));

        // Said in the run before the file is touched, so a process that ends anywhere from here leaves nothing unsaid.
        JsonStateFile.Write(fileSystem, layout.ConfigWriteFile, write, CancellationToken.None);

        return await CommittedAsync(run, context, layout, main, write, written: false, edit.Answer, hooks, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Settles what a run stopped between its write of config.json and the commit left: committed now, where the file still
    /// holds what the run wrote; nothing to do where it was committed or never written; and said, for a person to settle,
    /// where the file was changed since. Both null where there is nothing to say.
    /// </summary>
    /// <param name="run">The step that finds it.</param>
    /// <param name="place">The run.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="cancellationToken">Stops the wait for the tree's lock, and git.</param>
    public async Task<(string? Said, string? Refused)> SettledAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        if (!IsUnsettled(layout) || JsonStateFile.Read<ConfigWrite>(fileSystem, layout.ConfigWriteFile) is not { } write)
        {
            return (null, null);
        }

        var main = place.Repository;
        var left = $"This run was stopped while it wrote {write.What} into config.json";

        using var tree = await MainTreeWriteLock.TakeAsync(main, cancellationToken).ConfigureAwait(false);

        var status = await git.ReadStatusAsync(main, cancellationToken).ConfigureAwait(false);

        if (status.FirstOrDefault(OfTheFile) is not { } entry)
        {
            // Committed before the stop, or never written.
            if (await MadeBeforeTheStopAsync(main, write, cancellationToken).ConfigureAwait(false) is { } made)
            {
                await ledger.OwnAsync(layout, git, main, run.Instance, run.Attempt, write.Head, write.After, made, cancellationToken).ConfigureAwait(false);
            }

            FileHolds.RemoveRecord(fileSystem, layout.ConfigWriteFile);
            return (null, null);
        }

        var holds = Holds(context.Layout.ConfigFile);

        if (holds.AsSpan().SequenceEqual(write.Before))
        {
            // Put back, or never written, while the index alone holds it.
            await UnstagedAsync(main).ConfigureAwait(false);
            FileHolds.RemoveRecord(fileSystem, layout.ConfigWriteFile);
            return (null, null);
        }

        if (!holds.AsSpan().SequenceEqual(write.After))
        {
            return (null, $"{left}, and the file was changed since ({entry.Line.Trim()}). Nothing was written over it: commit what it is to hold, or undo it, then answer retry.");
        }

        if (place.OffItsBranch(run.Spelling, await git.GetBranchAsync(main, cancellationToken).ConfigureAwait(false), "committed") is { } off)
        {
            return (null, $"{left}, and did not commit it. {off}");
        }

        if (Staged(status.Where(other => !OfTheFile(other))) is { } held)
        {
            return (null, $"{left}, and did not commit it. It is committed alone, while the index holds {held}: commit or unstage that, then answer retry.");
        }

        using var hooks = await HooksAsync(context, main, cancellationToken).ConfigureAwait(false);

        return hooks.Refusal($"'{run.Spelling}'") is { } unisolated
            ? (null, $"{left}, and did not commit it; {unisolated}.")
            : await CommittedAsync(run, context, layout, main, write, written: true, "retry", hooks, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The commit a stopped run made of <paramref name="write"/>: the first since the write that changes config.json, made on
    /// the commit the run wrote it over, holding there what the run wrote, and that alone - or more, which a hook stages, under
    /// the message the run gave it. A message alone tells nothing, for a hook may change it; a person's commit of the write
    /// beside work of theirs is none of the run's, while one of the write alone is told apart from the run's by nothing git
    /// keeps, and holds nothing else. Null where there is none.
    /// </summary>
    private async Task<string?> MadeBeforeTheStopAsync(string main, ConfigWrite write, CancellationToken cancellationToken)
    {
        if (await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head || head == write.Head)
        {
            return null;
        }

        GitCommitEntry? first = null;
        await git.LogAsync(main, write.Head, head, [Relative], (commit, _) =>
        {
            first = commit;
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);

        if (first is null
            || !first.Parents.SequenceEqual(write.Head is null ? [] : [write.Head], StringComparer.Ordinal)
            || await git.ReadFileAtCommitAsync(main, first.Hash, Relative, cancellationToken).ConfigureAwait(false) is not { } holds
            || Lines(holds) != Lines(Encoding.UTF8.GetString(write.After)))
        {
            return null;
        }

        return first.Subject == write.Message.Split('\n')[0].TrimEnd()
            || await _commits.TookAsync(main, write.Head, first.Hash, cancellationToken).ConfigureAwait(false) is [Relative]
                ? first.Hash
                : null;

        // Git may keep the file's line endings otherwise than the tree does.
        static string Lines(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>Whether a write of config.json was left unsettled by a run that was stopped.</summary>
    /// <param name="layout">The run's layout.</param>
    public bool IsUnsettled(OrchestratorLayout layout) => fileSystem.IsFileOrUnlooked(layout.ConfigWriteFile);

    /// <summary>
    /// Writes what <paramref name="write"/> says, where it is not written, and commits it alone. Whatever keeps it from being
    /// committed, the file is put back where it still holds those bytes; one a person changed meanwhile is theirs, and left.
    /// </summary>
    private async Task<(string? Said, string? Refused)> CommittedAsync(FlowStepRun run, HarnessContext context, OrchestratorLayout layout, string main, ConfigWrite write, bool written, string answer, ExecutionIsolation hooks, CancellationToken cancellationToken)
    {
        var file = context.Layout.ConfigFile;
        var head = await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false);
        var settled = false;

        try
        {
            if (!written)
            {
                await fileSystem.WriteAllBytesAtomicAsync(file, write.After, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                _ = configs.Load(file);
            }
            catch (ConfigException refused)
            {
                var kept = await PutBackAsync(main, file, write).ConfigureAwait(false);
                Settle();
                return (null, $"config.json with {write.What} does not read, so it {Left(kept)}: {ReportText.Sentence(refused.Message)} Declare them there yourself, commit it, then answer {answer}.");
            }

            var messageFile = layout.InstanceCommitMessageFile(fileSystem, run.Instance);
            fileSystem.CreateDirectory(Path.GetDirectoryName(messageFile)!);
            fileSystem.WriteAllTextAtomic(messageFile, write.Message, cancellationToken);

            var made = await _commits.MadeAsync(main, [Relative], [], messageFile, context.Config.Commit.SignOff, WorkflowStepTypes.CommandLimitOf(run.Step), hooks.ForProcess, cancellationToken, hooks.GitAlone).ConfigureAwait(false);

            if (made.Refused is { } said)
            {
                var kept = await PutBackAsync(main, file, write).ConfigureAwait(false);
                Settle();
                return (null, $"config.json with {write.What} could not be committed, so it {Left(kept)}: {ReportText.Sentence(said.Message)}"
                    + (made.NotUnstaged is { } still ? $" It could not be unstaged either: {ReportText.Sentence(still.Message)}" : string.Empty)
                    + $" Put right what git reported, then answer {answer}.{hooks.BesideTheHooksWords}");
            }

            await ledger.OwnAsync(layout, git, main, run.Instance, run.Attempt, head, write.After, made.Sha!, CancellationToken.None).ConfigureAwait(false);
            Settle();

            var after = await hooks.AfterwardAsync(CancellationToken.None).ConfigureAwait(false);
            var stray = await _commits.StrayAsync(main, head, made.Sha!, [Relative], "git show --name-only", cancellationToken).ConfigureAwait(false);

            return ($"config.json now holds {write.What}, committed as {ReportText.Commit(made.Sha!)}"
                + (stray is null ? string.Empty : $", which is not that alone: {stray.Said}")
                + (after is null ? string.Empty : $", and {after}"), null);
        }
        finally
        {
            // Stopped, or failed, with nothing to say it by: put back where nothing was committed, and else left for the
            // run's next step to settle, which reads what the run kept of the write.
            if (!settled && await StandsAtAsync(main, head).ConfigureAwait(false)
                && await PutBackAsync(main, file, write).ConfigureAwait(false))
            {
                Settle();
            }
        }

        void Settle()
        {
            settled = true;
            FileHolds.RemoveRecord(fileSystem, layout.ConfigWriteFile);
        }

        static string Left(bool putBack) => putBack ? "was put back as it was" : "was left as it stands, for it was changed while the commit was made";
    }

    /// <summary>
    /// Whether the main checkout stands at <paramref name="head"/> still, so nothing was committed: no where git does not say,
    /// for a commit may have been made, and the write is then left for the step's next run to settle - what ended it stands.
    /// </summary>
    private async Task<bool> StandsAtAsync(string main, string? head)
    {
        try
        {
            return string.Equals(await git.ResolveCommitAsync(main, "HEAD", CancellationToken.None).ConfigureAwait(false), head, StringComparison.Ordinal);
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || unread is Processes.ProgramStartException)
        {
            return false;
        }
    }

    /// <summary>
    /// Takes the write out of the index, and out of the file where that holds the very bytes written. Whether the file is as
    /// it was: false where somebody changed it since, whose edit is never written over.
    /// </summary>
    private async Task<bool> PutBackAsync(string main, string file, ConfigWrite write)
    {
        var holds = Holds(file);
        var ours = holds.AsSpan().SequenceEqual(write.After);

        if (ours)
        {
            await fileSystem.WriteAllBytesAtomicAsync(file, write.Before, CancellationToken.None).ConfigureAwait(false);
        }

        await UnstagedAsync(main).ConfigureAwait(false);

        return ours || holds.AsSpan().SequenceEqual(write.Before);
    }

    private async Task UnstagedAsync(string main)
    {
        if ((await git.ReadStatusAsync(main, CancellationToken.None).ConfigureAwait(false)).Any(entry => entry.IsStaged && entry.Path.Text == Relative))
        {
            await publisher.UnstageAsync(main, [Relative], limit: null, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<ExecutionIsolation> HooksAsync(HarnessContext context, string main, CancellationToken cancellationToken)
    {
        var signsWithSsh = await GitSsh.SignsCommitsWithSshAsync(git, main, cancellationToken).ConfigureAwait(false);

        return await isolation.ForExecutionAsync(context.Config, ExecutionGrounds.OfHooks(context.Config, context.Layout.MainCheckoutRoot, main, signsWithSsh), context.Layout.MainCheckoutRoot, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The file's bytes; none where it is gone.</summary>
    private byte[] Holds(string file) => fileSystem.IsFileOrUnlooked(file) ? fileSystem.ReadAllBytes(file) : [];

    private static bool OfTheFile(GitStatusEntry entry)
        => entry.Path.Text == Relative || entry.Source?.Text == Relative || (entry.Path.Text.EndsWith('/') && Relative.StartsWith(entry.Path.Text, StringComparison.Ordinal));

    /// <summary>What of <paramref name="status"/> is staged, as a line names it; null where nothing is.</summary>
    private static string? Staged(IEnumerable<GitStatusEntry> status)
        => status.Where(entry => entry.IsStaged).Select(entry => entry.Line).ToList() is { Count: > 0 } held ? Names.Line(held, "git status") : null;
}
