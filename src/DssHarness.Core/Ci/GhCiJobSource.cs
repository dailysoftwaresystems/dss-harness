using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Ci;

/// <summary>Reads CI run and job metadata, and the checks of a commit, for the repository a command is standing in.</summary>
/// <remarks>
/// Every read may take the limit the source was given (<see cref="Within"/>) - a step's <c>timeoutMinutes</c> - else
/// <see cref="GhProcess.Limit"/>, and a read past it is not done (21), which a caller may ask again.
/// </remarks>
public interface ICiJobSource
{
    /// <summary>The newest run ids of <paramref name="workflow"/> on <paramref name="branch"/>.</summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="workflow">The workflow's name or file name.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="limit">How many runs, newest first.</param>
    /// <param name="cancellationToken">Stops the child process.</param>
    /// <exception cref="HarnessException">The forge could not be asked, so CI was not read.</exception>
    Task<IReadOnlyList<long>> ListRunsAsync(
        string repositoryRoot,
        string workflow,
        string branch,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>One run, with every job and step it recorded.</summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="runId">The run.</param>
    /// <param name="cancellationToken">Stops the child processes.</param>
    /// <exception cref="HarnessException">The run could not be read, so CI was not read.</exception>
    Task<CiRun> ReadRunAsync(string repositoryRoot, long runId, CancellationToken cancellationToken = default);

    /// <summary>Every check run the forge lists for <paramref name="commit"/>, the latest of each.</summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellationToken">Stops the child processes.</param>
    /// <exception cref="HarnessException">The checks could not be read, so CI was not read.</exception>
    Task<IReadOnlyList<CiCheckRun>> ListCheckRunsAsync(string repositoryRoot, string commit, CancellationToken cancellationToken = default);

    /// <summary>Every commit status the forge lists for <paramref name="commit"/>, the newest of each context.</summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="cancellationToken">Stops the child processes.</param>
    /// <exception cref="HarnessException">The statuses could not be read, so CI was not read.</exception>
    Task<IReadOnlyList<CiCommitStatus>> ListStatusesAsync(string repositoryRoot, string commit, CancellationToken cancellationToken = default);

    /// <summary>The whole log of one job, as the forge keeps it.</summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="jobId">The job.</param>
    /// <param name="cancellationToken">Stops the child process.</param>
    /// <exception cref="HarnessException">The log could not be read.</exception>
    Task<string> ReadJobLogAsync(string repositoryRoot, long jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every annotation of one check run, in the order the forge lists them, held to the count it gave for them: what a
    /// workflow wrote, what a problem matcher made of a line, and what the runner said of a step that failed.
    /// </summary>
    /// <param name="repositoryRoot">The repository to ask about.</param>
    /// <param name="checkRunId">The check run.</param>
    /// <param name="count">How many annotations the forge says it holds (<see cref="CiCheckRun.Annotations"/>).</param>
    /// <param name="cancellationToken">Stops the child processes.</param>
    /// <exception cref="HarnessException">The annotations could not be read, or fewer came back than the forge counts.</exception>
    Task<IReadOnlyList<CiAnnotation>> ReadAnnotationsAsync(string repositoryRoot, long checkRunId, int count, CancellationToken cancellationToken = default);

    /// <summary>
    /// This source with each of its reads given <paramref name="limit"/> - a step's <c>timeoutMinutes</c>, which its
    /// reads take where it says one - or, where null, the forge tool's own.
    /// </summary>
    /// <param name="limit">How long each read may take; null for the tool's own.</param>
    ICiJobSource Within(TimeSpan? limit);
}

/// <inheritdoc cref="ICiJobSource"/>
/// <remarks>
/// Read-only by construction: this issues GET requests through the forge's own command line, by
/// <see cref="GhProcess"/>, and nothing else. It never labels, re-runs or pushes, because re-triggering CI is a
/// person's call and a leg reported red is a stop to read rather than something to retry until it passes.
/// </remarks>
/// <param name="gh">Runs the forge's tool.</param>
/// <param name="limit">How long each read may take; null for the tool's own (<see cref="GhProcess.Limit"/>).</param>
public sealed class GhCiJobSource(GhProcess gh, TimeSpan? limit = null) : ICiJobSource
{
    /// <summary>What a read that did not answer leaves undone, as each of its refusals ends.</summary>
    private const string NotRead = "so CI was NOT read (this is not a pass)";

    /// <summary>How many entries one request asks for, which is the most the API will return at once.</summary>
    private const int PageSize = 100;

    /// <summary>Where a check that is a job of a workflow run points: the repository's name, the run's id, then the job's.</summary>
    private static readonly Regex JobAddress = LinearRegex.Compile(@"/(?<repository>[^/]+)/actions/runs/(?<run>\d+)/job/(?<job>\d+)");

    private readonly GhProcess _gh = gh;
    private readonly TimeSpan? _limit = limit;

    /// <inheritdoc/>
    public ICiJobSource Within(TimeSpan? limit) => new GhCiJobSource(_gh, limit);

    public async Task<IReadOnlyList<long>> ListRunsAsync(
        string repositoryRoot,
        string workflow,
        string branch,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var output = await RunAsync(
            repositoryRoot,
            [
                "run", "list",
                "--workflow", workflow,
                "--branch", branch,
                "--limit", limit.ToString(CultureInfo.InvariantCulture),
                "--json", "databaseId",
            ],
            cancellationToken).ConfigureAwait(false);

        using var document = Parse(output, $"the run list for '{workflow}' on {branch}");

        return [.. document.RootElement
            .EnumerateArray()
            .Select(run => run.TryGetProperty("databaseId", out var id) && id.TryGetInt64(out var value) ? value : 0)
            .Where(id => id != 0)];
    }

    public async Task<CiRun> ReadRunAsync(
        string repositoryRoot,
        long runId,
        CancellationToken cancellationToken = default)
    {
        var id = runId.ToString(CultureInfo.InvariantCulture);

        var runOutput = await RunAsync(
            repositoryRoot,
            ["api", $"repos/:owner/:repo/actions/runs/{id}"],
            cancellationToken).ConfigureAwait(false);

        using var run = Parse(runOutput, $"run {id}");

        var jobs = await ReadAllAsync(
            repositoryRoot,
            $"repos/:owner/:repo/actions/runs/{id}/jobs",
            "jobs",
            $"the jobs of run {id}",
            "job",
            ReadJob,
            cancellationToken).ConfigureAwait(false);

        return new CiRun(
            runId,
            Text(run.RootElement, "head_sha"),
            Text(run.RootElement, "head_branch"),
            Text(run.RootElement, "created_at"),
            Text(run.RootElement, "conclusion"),
            jobs)
        {
            Workflow = Text(run.RootElement, "name"),
            WorkflowPath = Text(run.RootElement, "path"),
        };
    }

    public Task<IReadOnlyList<CiCheckRun>> ListCheckRunsAsync(
        string repositoryRoot,
        string commit,
        CancellationToken cancellationToken = default)
        => ReadAllAsync(
            repositoryRoot,
            $"repos/:owner/:repo/commits/{Uri.EscapeDataString(commit)}/check-runs",
            "check_runs",
            $"the check runs of {commit}",
            "check run",
            ReadCheckRun,
            cancellationToken);

    public Task<IReadOnlyList<CiCommitStatus>> ListStatusesAsync(
        string repositoryRoot,
        string commit,
        CancellationToken cancellationToken = default)
        => ReadAllAsync(
            repositoryRoot,
            $"repos/:owner/:repo/commits/{Uri.EscapeDataString(commit)}/status",
            "statuses",
            $"the statuses of {commit}",
            "status",
            ReadStatus,
            cancellationToken);

    public Task<string> ReadJobLogAsync(
        string repositoryRoot,
        long jobId,
        CancellationToken cancellationToken = default)
        => _gh.RunAsync(
            repositoryRoot,
            ["api", $"repos/:owner/:repo/actions/jobs/{jobId.ToString(CultureInfo.InvariantCulture)}/logs"],
            $"so the log of job {jobId.ToString(CultureInfo.InvariantCulture)} was NOT read",
            _limit,
            cancellationToken);

    public Task<IReadOnlyList<CiAnnotation>> ReadAnnotationsAsync(
        string repositoryRoot,
        long checkRunId,
        int count,
        CancellationToken cancellationToken = default)
        => ReadAllAsync(
            repositoryRoot,
            $"repos/:owner/:repo/check-runs/{checkRunId.ToString(CultureInfo.InvariantCulture)}/annotations",
            member: null,
            $"the annotations of check run {checkRunId.ToString(CultureInfo.InvariantCulture)}",
            "annotation",
            ReadAnnotation,
            cancellationToken,
            count);

    /// <summary>
    /// Every entry of a listing, following the pages until the count the listing itself reports is reached.
    /// </summary>
    /// <param name="repositoryRoot">The repository to ask from.</param>
    /// <param name="address">The listing, without its page.</param>
    /// <param name="member">The member of each page that holds its entries; null where each page is the list itself.</param>
    /// <param name="subject">What is read, as a refusal names it.</param>
    /// <param name="entry">What one entry is, as a refusal counts them.</param>
    /// <param name="read">Reads one entry.</param>
    /// <param name="cancellationToken">Stops the requests.</param>
    /// <param name="counted">
    /// How many entries the listing holds, where the forge says it elsewhere than on its pages - a check run's count of
    /// its annotations; null where each page says it.
    /// </param>
    /// <exception cref="HarnessException">
    /// Fewer entries came back than the listing says it has, or a page holds no list of them. A page that was never
    /// fetched is a leg, or a check, that cannot be red: a listing wider than one page would quietly lose the entries past
    /// its end, and the gate would report every one it did see as green; a page of another shape read as empty would
    /// say there were none.
    /// </exception>
    private async Task<IReadOnlyList<T>> ReadAllAsync<T>(
        string repositoryRoot,
        string address,
        string? member,
        string subject,
        string entry,
        Func<JsonElement, T> read,
        CancellationToken cancellationToken,
        int? counted = null)
    {
        var collected = new List<T>();
        var total = counted ?? 0;

        for (var page = 1; ; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var output = await RunAsync(
                repositoryRoot,
                ["api", $"{address}?per_page={PageSize}&page={page}"],
                cancellationToken).ConfigureAwait(false);

            using var listed = Parse(output, subject);

            JsonElement array;

            if (member is null)
            {
                array = listed.RootElement;
            }
            else
            {
                total = Count(listed.RootElement) ?? total;

                if (listed.RootElement.ValueKind != JsonValueKind.Object || !listed.RootElement.TryGetProperty(member, out array))
                {
                    array = default;
                }
            }

            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    member is null
                        ? $"{GhProcess.Executable} answered no list for {subject}, {NotRead}."
                        : $"{GhProcess.Executable} answered no '{member}' list for {subject}, {NotRead}.");
            }

            var entries = array.EnumerateArray().Select(read).ToList();

            collected.AddRange(entries);

            if (entries.Count < PageSize)
            {
                break;
            }
        }

        // Checked rather than assumed. The count the listing reports is the only statement of how many there were,
        // and a gate reading fewer than that is reading a subset it cannot name.
        if (total > collected.Count)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{char.ToUpperInvariant(subject[0])}{subject[1..]} report {ReportText.Counted(total, entry)} and only {collected.Count} came back, so some were "
                + "never read. This is not a pass.");
        }

        return collected;
    }

    /// <summary>How many entries a page says the listing has in total.</summary>
    private static int? Count(JsonElement root)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("total_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var value) ? value : null;

    private static CiJob ReadJob(JsonElement job)
        => new(Text(job, "name") ?? string.Empty, Text(job, "conclusion"), ReadSteps(job))
        {
            Id = job.TryGetProperty("id", out var id) && id.TryGetInt64(out var value) ? value : null,
        };

    private static IReadOnlyList<CiStep> ReadSteps(JsonElement job)
    {
        if (!job.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. steps.EnumerateArray().Select(step => new CiStep(
            Text(step, "name") ?? string.Empty,
            Text(step, "conclusion"),
            Moment(step, "started_at"),
            Moment(step, "completed_at")))];
    }

    /// <summary>
    /// One check run: a job of a workflow run where the address it points at says which - the forge's own jobs point at
    /// <c>/actions/runs/&lt;run&gt;/job/&lt;job&gt;</c> - and a check of its own otherwise.
    /// </summary>
    private static CiCheckRun ReadCheckRun(JsonElement check)
    {
        var url = Text(check, "html_url") ?? Text(check, "details_url") ?? string.Empty;
        var job = JobAddress.Match(Text(check, "details_url") ?? url);

        return new CiCheckRun(
            Text(check, "name") ?? string.Empty,
            Text(check, "status") ?? string.Empty,
            Text(check, "conclusion"),
            url,
            job.Success ? long.Parse(job.Groups["run"].Value, CultureInfo.InvariantCulture) : null,
            job.Success ? long.Parse(job.Groups["job"].Value, CultureInfo.InvariantCulture) : null)
        {
            Id = check.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out var number) ? number : null,
            Annotations = check.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Object
                && output.TryGetProperty("annotations_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var annotations)
                    ? annotations
                    : 0,
            Repository = job.Success ? job.Groups["repository"].Value : null,
        };
    }

    /// <summary>
    /// One annotation as the forge keeps it: its place where it names a file - the forge writes <c>.github</c> for one
    /// that names none, its line then the line of the step's own log it was said on, no line of any file - its level,
    /// title, message and details.
    /// </summary>
    private static CiAnnotation ReadAnnotation(JsonElement annotation)
    {
        var path = Text(annotation, "path") is { Length: > 0 } named && named != CiAnnotation.NoFile ? named : null;

        return new CiAnnotation(
            path,
            path is null ? null : Whole(annotation, "start_line"),
            path is null ? null : Whole(annotation, "end_line"),
            path is null ? null : Whole(annotation, "start_column"),
            path is null ? null : Whole(annotation, "end_column"),
            Text(annotation, "annotation_level") ?? string.Empty,
            Text(annotation, "title") is { Length: > 0 } title ? title : null,
            Text(annotation, "message") ?? string.Empty,
            Text(annotation, "raw_details") is { Length: > 0 } details ? details : null);

        // The forge writes null for a column it does not know: a number below one names no place either.
        static int? Whole(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0 ? number : null;
    }

    private static CiCommitStatus ReadStatus(JsonElement status)
        => new(
            Text(status, "context") ?? string.Empty,
            Text(status, "state") ?? string.Empty,
            Text(status, "target_url") ?? string.Empty,
            Text(status, "description"));

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? Moment(JsonElement element, string name)
        => Text(element, name) is { Length: > 0 } text
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var moment)
                ? moment
                : null;

    private static JsonDocument Parse(string output, string subject)
    {
        try
        {
            return JsonDepth.ParseDocument(output);
        }
        catch (JsonException ex)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{GhProcess.Executable} answered something that is not JSON for {subject}, so CI was NOT read "
                + $"(this is not a pass): {ReportText.Sentence(ex.Message)}");
        }
    }

    private Task<string> RunAsync(string repositoryRoot, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => _gh.RunAsync(repositoryRoot, arguments, NotRead, _limit, cancellationToken);
}
