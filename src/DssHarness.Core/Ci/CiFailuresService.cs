using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Ci;

/// <summary>What <c>read-ci-failures</c> is asked.</summary>
/// <param name="StartDirectory">A directory inside the repository.</param>
public sealed record CiFailuresRequest(string StartDirectory)
{
    /// <summary>The commit whose checks are read, any name git gives one; null for the one checked out, or the run's.</summary>
    public string? Commit { get; init; }

    /// <summary>The one workflow run whose jobs are read; null for every check of the commit.</summary>
    public long? Run { get; init; }

    /// <summary>An item an earlier reading named, <c>&lt;job&gt;/&lt;item&gt;</c>, read whole in place of the checks; null for the checks.</summary>
    public string? Item { get; init; }
}

/// <summary>One thing red checks failed by, said once however many of them it failed.</summary>
/// <param name="Test">The test that failed, by the id its framework gives it; null for an error no test said.</param>
/// <param name="Outcome">How the test ended - <c>failed</c>, <c>errored</c>, <c>timedOut</c>, <c>crashed</c> - or <c>error</c>; or <see cref="Running"/>.</param>
/// <param name="Message">What it said, whole; null where it said nothing.</param>
/// <param name="At">The first line of the repository's own its stack names, as <c>file:line</c>; null where none does.</param>
/// <param name="In">Each job it failed, by its place in <see cref="CiFailuresReport.Jobs"/>, with the id of the item of the job's digest it is.</param>
public sealed record CiFailure(string? Test, string Outcome, string? Message, string? At, IReadOnlyList<(int Job, string Item)> In)
{
    /// <summary>The outcome of what is no failure: a test last said to be running in a job that ended with no word of its tests' end.</summary>
    public const string Running = "running";
}

/// <summary>One red check, with where its log is and what is said of it beside what failed in it.</summary>
/// <param name="Check">The check, as the wait for a commit's checks reads it.</param>
/// <param name="Id">The number its items and its log are named by - its job's, else its check run's; null for a commit status.</param>
/// <param name="Log">The file its log is kept in; null where there is none.</param>
/// <param name="FailedTests">How many tests its log says failed.</param>
/// <param name="LastLines">The last lines up to where its last step failed, but for the rows of tests that passed or were skipped, where nothing in it says a test or an error; empty where one does.</param>
public sealed record CiFailedJob(CiRedCheck Check, long? Id, string? Log, int FailedTests, IReadOnlyList<string> LastLines)
{
    /// <summary>What the step it failed in says itself failed it, each line it marked an error; empty where it marked none, where the step was cut off, or where <see cref="LastLines"/> is.</summary>
    public IReadOnlyList<string> SaidWhy { get; init; } = [];
}

/// <summary>What <c>read-ci-failures</c> found.</summary>
/// <param name="Reading">The checks, as they stood when they were read.</param>
/// <param name="Failures">What failed, each thing once, in the order first met.</param>
/// <param name="Jobs">Each red check.</param>
public sealed record CiFailuresReport(CiChecksReading Reading, IReadOnlyList<CiFailure> Failures, IReadOnlyList<CiFailedJob> Jobs);

/// <summary>One item of a red check's digest, read whole.</summary>
/// <param name="Item">The item (<see cref="ResultDigest.Item"/>).</param>
/// <param name="Name">The name it was asked by.</param>
public sealed record CiFailureItem(System.Text.Json.Nodes.JsonObject Item, string Name);

/// <summary>
/// <c>read-ci-failures</c>: what a commit's red checks failed by - each failed test once, with its message, its place and the
/// jobs it failed in - as a <c>ci-wait</c> step digests them for an agent, for whoever types it. It reads the checks once, as
/// they stand, keeps each red job's log whole beside the tree's own runs, and starts nothing.
/// </summary>
/// <param name="contextLoader">Finds the repository.</param>
/// <param name="git">Names the commit.</param>
/// <param name="legs">Reads the run asked for, its jobs classified.</param>
/// <param name="checks">Reads the checks.</param>
/// <param name="values">Reads the repository's runner secrets, which the logs are masked by.</param>
/// <param name="fileSystem">Keeps each red job's log and digest.</param>
public sealed class CiFailuresService(
    IHarnessContextLoader contextLoader,
    IGitClient git,
    ICiLegsService legs,
    ICiChecksService checks,
    ActionValuesReader values,
    IFileSystem fileSystem) : IUseCase
{
    /// <summary>The command's name.</summary>
    public const string CommandName = "read-ci-failures";

    /// <summary>The directory, beside the tree's runs, each red job's log and digest are kept in.</summary>
    internal const string DirectoryName = "ci";

    /// <summary>What ends the name of the file that says a job's log and digest are kept whole (<see cref="Whole"/>).</summary>
    private const string KeptWhole = ".kept";

    /// <summary>
    /// This build of the tool, which a digest is kept of a job's log by: another may read more in it, or write it otherwise, so
    /// what another kept is read of the forge again.
    /// </summary>
    private static readonly string Reader = typeof(CiFailuresService).Module.ModuleVersionId.ToString();

    /// <summary>Reads what failed among the checks <paramref name="request"/> names.</summary>
    /// <param name="request">Which checks.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<CiFailuresReport> ReadAsync(CiFailuresRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var context = await contextLoader.LoadAsync(request.StartDirectory, cancellationToken).ConfigureAwait(false);
        var (commit, run) = await CommitAsync(context.Layout.RepositoryRoot, request, cancellationToken).ConfigureAwait(false);
        var directory = Directory(context.Layout);
        var held = new ConcurrentDictionary<long, CiRedKept?>();
        var reading = await checks.WaitAsync(request.StartDirectory, new CiChecksRequest(commit, CommandName) { Once = true, Run = request.Run, Classified = run, Kept = job => held.GetOrAdd(job, Held, directory) is not null }, cancellationToken).ConfigureAwait(false);

        if (reading.Red.Count == 0)
        {
            return new CiFailuresReport(reading, [], []);
        }

        var mask = await values.ReadAsync(context.Layout.RunnerEnvDirectory, context.Layout.RunnerSecretsDirectory, cancellationToken).ConfigureAwait(false);
        RunRecordsIgnore.Keep(fileSystem, context.Layout);

        var jobs = new List<CiFailedJob>();
        var failures = new List<(CiFailure Failure, List<(int Job, string Item)> In)>();
        var saidAt = new Dictionary<(string? Test, string Outcome, string? Message, string? At), int>();

        foreach (var check in reading.Red)
        {
            var id = check.Check.JobId ?? check.Check.CheckRunId;
            var before = check.Check.JobId is { } known ? held.GetValueOrDefault(known) : null;
            var kept = before ?? CiRedKept.Of(fileSystem, directory, check, mask.Redact, context.Config.Results.Matchers, cancellationToken);
            var tests = kept.Digest?.Failures ?? [];

            if (before is null && id is { } number && kept.Digest is not null)
            {
                fileSystem.CreateDirectory(directory);
                DigestKept.Keep(fileSystem, PlaceOf(directory, number), kept.Digest);
            }

            // A job is known whole, and never read of the forge again, once nothing of it is left unread.
            if (before is null && id is { } whole && kept.Log is not null && kept.Digest is not null && check.Unread is null)
            {
                fileSystem.WriteAllTextAtomic(PlaceOf(directory, whole) + KeptWhole, Whole(kept.Log, kept.Text!), cancellationToken);
            }

            for (var at = 0; at < tests.Count; at++)
            {
                Say(new CiFailure(tests[at].Id, tests[at].Outcome, ResultDigest.MessageWhole(tests[at]), ResultDigest.PlaceSaid(tests[at]), []), ResultDigest.ItemIds.Failure(at));
            }

            // A job no test of which failed is said by its errors - a compiler's, a package manager's, a script's - and one that
            // printed none this tool reads by the last lines up to where it failed. One whose program a signal ended says so
            // beside its failed tests, which are not why it ended, and names the tests that still ran as it was last heard of.
            var errors = kept.Digest is null
                ? []
                : kept.Digest.Diagnostics.Index().Where(one => one.Item.Severity == "error" && (tests.Count == 0 || one.Item.Tool == ShellSignalParser.Tool)).ToList();
            var running = errors.Count == 0 ? [] : kept.Digest!.Diagnostics.Index().Where(one => one.Item.Code == DotNetTestParser.RunningCode).ToList();

            foreach (var (at, error) in errors)
            {
                Say(new CiFailure(null, "error", $"{error.Tool}{(error.Code is { } code ? $" {code}" : string.Empty)}: {error.Message}", ResultDigest.PlaceSaid(error), []), ResultDigest.ItemIds.Diagnostic(at));
            }

            foreach (var (at, still) in running)
            {
                Say(new CiFailure(null, CiFailure.Running, still.Message, null, []), ResultDigest.ItemIds.Diagnostic(at));
            }

            var (last, why) = tests.Count == 0 && errors.Count == 0 ? LastLines(kept.Text) : ([], []);
            jobs.Add(new CiFailedJob(check, id, kept.Log, tests.Count, last) { SaidWhy = why });

            void Say(CiFailure failure, string item)
            {
                var key = (failure.Test, failure.Outcome, failure.Message, failure.At);

                if (!saidAt.TryGetValue(key, out var place))
                {
                    saidAt[key] = place = failures.Count;
                    failures.Add((failure, []));
                }

                failures[place].In.Add((jobs.Count, item));
            }
        }

        return new CiFailuresReport(reading, [.. failures.Select(one => one.Failure with { In = one.In })], jobs);
    }

    /// <summary>Reads one item an earlier reading named, whole, from the digest that reading kept.</summary>
    /// <param name="request">The request, naming the item.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">The item is spelled as none is (10), or no reading here kept it (13).</exception>
    public async Task<CiFailureItem> ReadItemAsync(CiFailuresRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Item);

        var context = await contextLoader.LoadAsync(request.StartDirectory, cancellationToken).ConfigureAwait(false);

        if (request.Item.Split('/') is not [var job, var item]
            || !long.TryParse(job, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || ResultDigest.ItemIds.Read(item) is null)
        {
            throw new HarnessException(HarnessExit.UsageError, $"'{request.Item}' is no item: one is named by its job's number and its own id, as a reading's lines name it - 162022028868/f1.");
        }

        ResultDigest? digest;

        try
        {
            digest = DigestKept.Read(fileSystem, PlaceOf(Directory(context.Layout), number));
        }
        catch (JsonException ex)
        {
            throw new HarnessException(HarnessExit.Refused, $"What a reading in this tree kept of job {job} does not read: {DigestKept.WhyUnread(ex)}. Run '{ToolPackage.Command} {CommandName}' of its commit or its run again, which reads the job of the forge again.");
        }

        _ = digest ?? throw new HarnessException(HarnessExit.Refused, $"No reading in this tree kept what job {job} failed by: run '{ToolPackage.Command} {CommandName}' of its commit or its run first.");

        return digest!.Item(item) is { } found
            ? new CiFailureItem(found, request.Item)
            : throw new HarnessException(HarnessExit.Refused, $"Job {job} holds no item '{item}': it holds {digest.Held()}.");
    }

    /// <summary>The directory the logs and the digests of CI's red jobs are kept in, of the tree the command is typed in.</summary>
    private static string Directory(HarnessLayout layout) => Path.Combine(layout.RunsDirectory, DirectoryName);

    /// <summary>
    /// What an earlier reading kept of a job whole - its log, and the digest of all the forge said of it; null where none did, or
    /// another build of the tool, or what it kept does not read as it was kept: the job is read of the forge again, and kept anew.
    /// </summary>
    private CiRedKept? Held(long job, string directory)
    {
        try
        {
            if (!fileSystem.IsFileOrUnlooked(PlaceOf(directory, job) + KeptWhole)
                || fileSystem.ReadAllText(PlaceOf(directory, job) + KeptWhole) is not { } whole
                || whole.Split('\n') is not [_, _, { Length: > 0 } name]
                || Path.GetFileName(name) != name
                || !fileSystem.IsFileOrUnlooked(Path.Combine(directory, name)))
            {
                return null;
            }

            var log = Path.Combine(directory, name);
            var text = fileSystem.ReadAllText(log);

            return whole == Whole(log, text) && DigestKept.Read(fileSystem, PlaceOf(directory, job)) is { } digest ? new CiRedKept(log, text, digest) : null;
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>What says a job is kept whole: the build that read it, the hash of its log's text, and the log's name.</summary>
    private static string Whole(string log, string text) => $"{Reader}\n{FileContentHash.OfText(text)}\n{Path.GetFileName(log)}";

    /// <summary>What a job's digest is kept beside (<see cref="DigestKept.FileOf"/>).</summary>
    private static string PlaceOf(string directory, long number) => Path.Combine(directory, number.ToString(CultureInfo.InvariantCulture));

    /// <summary>The commit whose checks are read, with the run asked for, where one was, which names it.</summary>
    private async Task<(string Commit, CiRunReport? Run)> CommitAsync(string root, CiFailuresRequest request, CancellationToken cancellationToken)
    {
        if (request.Run is { } run)
        {
            var read = await legs.ClassifyRunAsync(root, run, readTimeLimit: null, cancellationToken).ConfigureAwait(false);

            return read.Run.HeadSha is { } sha ? (sha, read)
                : throw new HarnessException(HarnessExit.CommandFailed, $"Run {run.ToString(CultureInfo.InvariantCulture)} names no commit, so CI was NOT read. This is not a pass.");
        }

        var named = request.Commit ?? "HEAD";

        return await git.ResolveCommitAsync(root, named, cancellationToken).ConfigureAwait(false) is { } commit ? (commit, null)
            : throw new HarnessException(HarnessExit.Refused, $"'{named}' names no commit here, so CI was NOT read. This is not a pass.");
    }

    /// <summary>
    /// What the step a job failed in printed, up to the line the forge ends it with, its last page where that is longer - of a
    /// log with no such line, its last step's - with no row of a test that passed or was skipped, which says nothing of why; and
    /// the lines of it that step marked an error itself, every one, where the step ended with a code of its own.
    /// </summary>
    private static (IReadOnlyList<string> Last, IReadOnlyList<string> Why) LastLines(string? log)
    {
        if (log is null)
        {
            return ([], []);
        }

        var step = new Step();
        (IReadOnlyList<string>, IReadOnlyList<string>)? marked = null;

        foreach (var text in TestRows.Without(Printed()))
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                step.Last.Add(text);
            }

            if (step.Ends)
            {
                marked = (step.Last.ToList(), step.Why);
                step.Ends = false;
            }
        }

        // A step the runner never ended with a code was cut off, by a limit of time or somebody's word, and what is marked an
        // error in it is the runner's word of that: where it hung stands in its last lines.
        return marked ?? (step.Last.ToList(), []);

        // Each line as the parsers read it. A step that failed said why in its own output: what the steps before it printed, and
        // what the runner says it runs under, is no part of it.
        IEnumerable<string> Printed()
        {
            var titled = false;

            foreach (var line in CiLog.Of(log))
            {
                if (line.StepBegins || (titled && line.FoldEnds))
                {
                    step = new Step();
                    titled = line.StepBegins;
                }

                var text = PhaseParsers.AsRead(line.Line.Text);

                if (line.SaysWhy)
                {
                    step.Why.Add(text);
                }

                step.Ends = line.StepExit is not null;

                yield return text;
            }
        }
    }

    /// <summary>What a step of a job is read to have printed so far.</summary>
    private sealed class Step
    {
        public LastLinesRing Last { get; } = new(PhaseResult.TailRoom);

        public List<string> Why { get; } = [];

        /// <summary>Whether the line just read is the one the forge ends the step with.</summary>
        public bool Ends { get; set; }
    }
}
