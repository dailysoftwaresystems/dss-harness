using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What the workflow cache holds, and its pruning: the verbs' answer, said as lines or as JSON.</summary>
/// <param name="Directory">The cache's own directory, where its entries, blobs and resolutions land.</param>
/// <param name="Listed">Each entry, as the cache lists it: said one line each (<see cref="WorkflowCacheService.EntryLine"/>).</param>
/// <param name="Unread">Each file of the cache's own that does not read as it writes it, and why.</param>
/// <param name="Pruning">What the pruning removed and could not; null for a listing.</param>
public sealed record WorkflowCacheReport(string Directory, IReadOnlyList<WorkflowCacheListed> Listed, IReadOnlyList<WorkflowCacheUnread> Unread, WorkflowCachePruning? Pruning = null);

/// <summary>
/// Reads and prunes the hash cache of remote workflows: <c>workflow-cache list</c> says each entry the cache holds, and
/// <c>workflow-cache prune</c> removes the entries no run used for its days, the resolutions that named them and the
/// blobs no entry left holds.
/// </summary>
public interface IWorkflowCacheService : IUseCase
{
    /// <summary>Lists the workflow cache: every entry it holds, and every file of its own that does not read as it writes it.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// No directory of this user's own could be named (<see cref="WorkflowCache.FailedExit"/>); or the disk would not give
    /// a record of it (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    Task<WorkflowCacheReport> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Prunes the entries no run used, and none was fetched, for <paramref name="unusedDays"/> days.</summary>
    /// <param name="unusedDays">The days an entry may go unused before it is pruned: 0 or more, any number (<see cref="WorkflowCache.Prune"/>).</param>
    /// <param name="cancellationToken">Stops the pruning before it begins.</param>
    /// <exception cref="HarnessException">
    /// The days are below 0 (<see cref="HarnessExit.UsageError"/>), with nothing removed; no directory of this user's own
    /// could be named (<see cref="WorkflowCache.FailedExit"/>); or the cache's lock could not be opened, in the code its
    /// opening gives; or the disk would not give a record of it (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    Task<WorkflowCacheReport> PruneAsync(int unusedDays, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IWorkflowCacheService"/>
public sealed class WorkflowCacheService(WorkflowCache cache, TimeProvider clock) : IWorkflowCacheService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "workflow-cache";

    private readonly WorkflowCache _cache = cache;
    private readonly TimeProvider _clock = clock;

    /// <inheritdoc/>
    public Task<WorkflowCacheReport> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var listing = _cache.List();

        return Task.FromResult(new WorkflowCacheReport(_cache.Directory, listing.Entries, listing.Unread));
    }

    /// <inheritdoc/>
    public Task<WorkflowCacheReport> PruneAsync(int unusedDays, CancellationToken cancellationToken = default)
    {
        // Below none would move the cut-off into the future and prune every entry; any number above is a cut-off, clamped
        // at the clock's start.
        if (unusedDays < 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"--unused-days is {unusedDays.ToString(CultureInfo.InvariantCulture)}; it is a number of days, 0 or more. Nothing was removed from the workflow cache"
                    + (WorkflowCache.DefaultDirectoryIfNamed() is { } directory ? $" '{directory}'." : "."));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var pruning = _cache.Prune(unusedDays, _clock.GetUtcNow());

        return Task.FromResult(new WorkflowCacheReport(_cache.Directory, [], pruning.Unread, pruning));
    }

    /// <summary>
    /// One entry, one line, as list says it: where it came from, its commit, its files and bytes - and the blobs of it
    /// not there, where any are not, and those that could not be looked at, the first of them named with why - when it was fetched and last used, and the refs whose newest resolution it is. The
    /// commit is named as every message names one (<see cref="ReportText.Commit"/>), and whole where the line is a
    /// --json document's, which carries every value as it is.
    /// </summary>
    /// <param name="listed">The entry, as the cache lists it.</param>
    /// <param name="wholeCommit">Whether the commit is named whole: the --json document's line.</param>
    public static string EntryLine(WorkflowCacheListed listed, bool wholeCommit = false)
    {
        ArgumentNullException.ThrowIfNull(listed);

        var entry = listed.Entry;

        return $"{entry.Repository} at {(wholeCommit ? entry.Commit : ReportText.Commit(entry.Commit))}: {entry.Path} ({ReportText.Counted(entry.Files.Count, "file")}, {listed.Bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes"
            + (listed.Missing > 0 ? $", {ReportText.Counted(listed.Missing, "blob")} of it not there - it is fetched again where a use resolves to it" : string.Empty)
            + (listed.Unlooked is [var first, ..]
                ? $", {ReportText.Counted(listed.Unlooked.Count, "blob")} of it that could not be looked at, the first '{first.File}': {first.Why.TrimEnd('.')}"
                : string.Empty)
            + $", fetched {Day(entry.FetchedAt)}, last used {Day(entry.LastUsedAt)}"
            + string.Concat(listed.Resolutions.Select(resolution => $", the newest resolution of {(resolution.Branch ? "the branch" : "the tag")} {resolution.Ref} on {Day(resolution.ResolvedAt)}"))
            + ")";
    }

    private static string Day(DateTimeOffset when) => when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Turns what workflow-cache did into what it prints.</summary>
public static class WorkflowCacheReports
{
    /// <summary>
    /// What workflow-cache reports, naming the cache's directory on every line it ends on: a listing, and a pruning that did
    /// all it was to - a listing beside a file of the cache's own that does not read as it writes it is not done, and says
    /// each (<see cref="WorkflowCache.FailedExit"/>), and a pruning that could not remove a file or read one so is not done
    /// either, says each and ends in the code its one owner gives what it met (<see cref="WorkflowCachePruning.ExitCode"/>).
    /// </summary>
    /// <param name="report">What was read or pruned.</param>
    /// <param name="json">Whether to write the result as JSON instead of as lines.</param>
    public static CommandOutcome Render(WorkflowCacheReport report, bool json)
    {
        ArgumentNullException.ThrowIfNull(report);

        var unread = report.Unread.Select(file => $"could not be read: '{file.File}': {file.Why}");

        if (report.Pruning is { } pruning)
        {
            var notRemoved = pruning.NotRemoved.Select(file => $"could not be removed: '{file.File}': {file.Why}");
            var pruned = $"pruned {ReportText.Counted(pruning.Entries, "entry")} and {ReportText.Counted(pruning.Blobs, "blob")} from the workflow cache '{report.Directory}'";
            var outcome = pruning.Whole
                ? CommandOutcome.Ok(pruned)
                : CommandOutcome.Failed(
                    pruning.ExitCode,
                    $"{pruned}, and did not finish: "
                        + ReportText.Clauses(new[]
                            {
                                pruning.NotRemoved.Count == 0 ? null : $"{ReportText.Counted(pruning.NotRemoved.Count, "file")} could not be removed",
                                pruning.Unread.Count == 0 ? null : $"{ReportText.Counted(pruning.Unread.Count, "file")} of its own could not be read, so no blob was removed",
                                pruning.Stopped is { } stopped ? $"it stopped part way: {KnownCauses.MeaningAmong(stopped).Message.TrimEnd('.')}" : null,
                            }.OfType<string>(), "and")
                        + "; run it again once they can be",
                    [.. notRemoved, .. unread]);

            return outcome with
            {
                Data = json ? [Document(report.Directory, report).ToText(ReportJson.Options)] : [],
                Quiet = json,
                Details = json ? null : outcome.Details,
            };
        }

        var holds = report.Listed.Count == 0
            ? $"the workflow cache '{report.Directory}' holds no entry; a remote workflow a use names fills it"
            : $"the workflow cache '{report.Directory}' holds {ReportText.Counted(report.Listed.Count, "entry")}";

        var listing = report.Unread.Count == 0
            ? CommandOutcome.Ok(holds)
            : CommandOutcome.Failed(WorkflowCache.FailedExit, $"{holds}, and {ReportText.Counted(report.Unread.Count, "file")} of its own could not be read");

        return listing with
        {
            Data = json ? [Document(report.Directory, report).ToText(ReportJson.Options)] : [],
            Quiet = json,
            Details = json ? null : [.. report.Listed.Select(listed => WorkflowCacheService.EntryLine(listed)), .. unread],
        };
    }

    /// <summary>
    /// The document workflow-cache answers with where it stops before it read anything: its own, nothing listed or
    /// pruned, the cache's directory where one can be named, after the code it exits with and the line it ends on.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, Document(WorkflowCache.DefaultDirectoryIfNamed(), report: null));

    private static JsonObject Document(string? directory, WorkflowCacheReport? report)
        => new()
        {
            ["cache"] = directory,
            ["entries"] = report is null || report.Pruning is not null ? null : new JsonArray([.. report.Listed.Select(listed => (JsonNode)WorkflowCacheService.EntryLine(listed, wholeCommit: true)!)]),
            ["unread"] = report is null ? null : Files(report.Unread.Select(file => (file.File, file.Why))),
            ["prunedEntries"] = report?.Pruning?.Entries,
            ["prunedBlobs"] = report?.Pruning?.Blobs,
            ["notRemoved"] = report?.Pruning is { } pruning ? Files(pruning.NotRemoved.Select(file => (file.File, file.Why))) : null,
            ["stopped"] = report?.Pruning?.Stopped is { } stopped ? KnownCauses.MeaningAmong(stopped).Message : null,
        };

    private static JsonArray Files(IEnumerable<(string File, string Why)> files)
        => new([.. files.Select(file => (JsonNode)new JsonObject { ["file"] = file.File, ["why"] = file.Why })]);
}
