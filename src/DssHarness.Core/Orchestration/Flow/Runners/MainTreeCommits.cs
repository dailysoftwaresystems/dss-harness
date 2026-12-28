using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a commit holds other than the paths it was made of, over the commit the branch named before it.</summary>
/// <param name="Said">What is wrong with it, as a clause: what it stands on, what it took besides, what it left out.</param>
/// <param name="Undo">The git command that undoes it.</param>
/// <param name="Besides">Each path it took besides.</param>
/// <param name="Without">Each path it left out.</param>
internal sealed record CommitStray(string Said, string Undo, IReadOnlyList<string> Besides, IReadOnlyList<string> Without);

/// <summary>
/// The one way the engine commits in the main checkout, under the tree's lock its caller holds: explicit paths staged and
/// committed once, unstaged again where git refuses; and what it made held to those paths alone.
/// </summary>
/// <param name="git">Reads what the commit holds.</param>
/// <param name="publisher">Stages, commits and unstages.</param>
internal sealed class MainTreeCommits(IGitClient git, IGitPublisher publisher)
{
    /// <summary>How a commit ended: its id, or git's refusal with, where the paths could not be unstaged either, that one.</summary>
    /// <param name="Sha">The commit made.</param>
    /// <param name="Refused">What git refused with - a hook among the reasons.</param>
    /// <param name="NotUnstaged">Why what was staged is staged still; null where it was unstaged.</param>
    internal sealed record Made(string? Sha, HarnessException? Refused = null, HarnessException? NotUnstaged = null);

    /// <summary>Stages the paths and commits them. A command that did not finish in time leaves them staged, and is raised as it came.</summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="present">Paths whose files the work tree holds.</param>
    /// <param name="deleted">Paths whose files it no longer holds.</param>
    /// <param name="messageFile">The file that holds the message.</param>
    /// <param name="signOff">Whether to add a sign-off.</param>
    /// <param name="limit">How long each command may take; null for its own.</param>
    /// <param name="isolation">What the commit's hooks run inside; null for none.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="hooksOff">Whether git runs no hook of the repository's (<see cref="ExecutionIsolation.GitAlone"/>).</param>
    public async Task<Made> MadeAsync(string main, IReadOnlyList<string> present, IReadOnlyList<string> deleted, string messageFile, bool signOff, TimeSpan? limit, Processes.ProcessIsolation? isolation, CancellationToken cancellationToken, bool hooksOff = false)
    {
        try
        {
            await publisher.StageAsync(main, present, deleted, limit, cancellationToken).ConfigureAwait(false);
            return new(await publisher.CommitAsync(main, messageFile, signOff, limit, isolation, cancellationToken, hooksOff).ConfigureAwait(false));
        }
        catch (HarnessException refused) when (KnownCauses.Answerable(refused) && (refused.ExitCode == HarnessExit.CommandFailed || refused.GitFailed))
        {
            try
            {
                await publisher.UnstageAsync(main, [.. present, .. deleted], limit, CancellationToken.None).ConfigureAwait(false);
            }
            catch (HarnessException unstaging) when (KnownCauses.Answerable(unstaging) && (unstaging.ExitCode is HarnessExit.CommandFailed or HarnessExit.Incomplete || unstaging.GitFailed))
            {
                return new(null, refused, unstaging);
            }

            return new(null, refused);
        }
    }

    /// <summary>
    /// What of <paramref name="sha"/> is not <paramref name="paths"/> alone over <paramref name="head"/>: a hook may move the
    /// branch to a commit of its own, standing on another that carries anything, or stage more into this one, and git may
    /// leave a path of it out. Null where it is theirs alone. One that is not is never undone here: history is a person's.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="head">The commit the branch named before; null where it had none.</param>
    /// <param name="sha">The commit made.</param>
    /// <param name="paths">The paths it was made of.</param>
    /// <param name="heldIn">Where every one of <paramref name="paths"/> is listed, as a line that names some says it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task<CommitStray?> StrayAsync(string main, string? head, string sha, IReadOnlyList<string> paths, string heldIn, CancellationToken cancellationToken)
    {
        var parents = await git.ParentsOfAsync(main, sha, cancellationToken).ConfigureAwait(false);
        var standsElsewhere = !parents.SequenceEqual(head is null ? [] : [head], StringComparer.Ordinal);
        var took = await TookAsync(main, head, sha, cancellationToken).ConfigureAwait(false);
        var besides = took.Except(paths, StringComparer.Ordinal).ToList();
        var without = paths.Except(took, StringComparer.Ordinal).ToList();

        if (!standsElsewhere && besides.Count == 0 && without.Count == 0)
        {
            return null;
        }

        return new CommitStray(
            ReportText.Clauses([
                .. standsElsewhere ? [$"it stands on {Standing(parents)}, not on {(head is null ? "nothing" : ReportText.Commit(head))} alone, the commit the branch named before it"] : Array.Empty<string>(),
                .. besides.Count > 0 ? [$"it took {Quoted(besides, "git show --name-only")} besides"] : Array.Empty<string>(),
                .. without.Count > 0 ? [$"it left {Quoted(without, heldIn)} out"] : Array.Empty<string>()], "and"),
            head is null ? "git update-ref -d HEAD" : $"git reset --soft {head}",
            besides,
            without);
    }

    /// <summary>
    /// The paths the commit <paramref name="sha"/> took over <paramref name="head"/>, the commit the branch named before it:
    /// each it changes against that one, or each it holds where there was none - a name that is not UTF-8 as git quotes it.
    /// </summary>
    public async Task<IReadOnlyList<string>> TookAsync(string main, string? head, string sha, CancellationToken cancellationToken)
    {
        var names = head is null
            ? await git.ListFilesAtCommitAsync(main, sha, cancellationToken).ConfigureAwait(false)
            : await git.ListNamesChangedBetweenAsync(main, head, sha, cancellationToken).ConfigureAwait(false);

        return [.. names.Select(name => name.IsUtf8 ? name.Text : name.Quoted).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>What a commit stands on, as a refusal says it: its parents' short ids, every one the line has room for, or nothing.</summary>
    private static string Standing(IReadOnlyList<string> parents)
        => parents.Count == 0 ? "nothing" : Names.Line([.. parents.Select(ReportText.Commit)], "git log -1 --format=%P");

    private static string Quoted(IReadOnlyList<string> paths, string whole) => Names.Line([.. paths.Select(path => $"'{path}'")], whole);
}
