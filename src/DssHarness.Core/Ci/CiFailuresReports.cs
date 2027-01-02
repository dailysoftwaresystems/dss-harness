using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Ci;

/// <summary>Turns what a commit's red checks failed by into what <c>read-ci-failures</c> prints: each thing that failed first, once, then each red job.</summary>
public static class CiFailuresReports
{
    /// <summary>What a reading of the checks reports.</summary>
    /// <param name="report">What was found.</param>
    /// <param name="json">Whether to write one JSON document instead of lines.</param>
    public static CommandOutcome Render(CiFailuresReport report, bool json)
    {
        ArgumentNullException.ThrowIfNull(report);

        var reading = report.Reading;
        var standing = reading.Checks.Count == 0
            ? $"no check of {ReportText.Commit(reading.Commit)} is listed, so nothing was verified: its checks have not begun, or it was never pushed. This is not a pass."
            : $"{ReportText.Commit(reading.Commit)}: {ReportText.Counted(reading.Checks.Count, "check")}, {string.Join(", ", Counts(reading))}";
        var exitCode = reading.Found switch
        {
            CiChecksFound.Green => HarnessExit.Success,
            CiChecksFound.Red => CiExit.LegRed,
            CiChecksFound.None => CiExit.MatrixDidNotRun,
            _ => HarnessExit.Incomplete,
        };

        if (json || report.Jobs.Count == 0)
        {
            return new CommandOutcome(exitCode, standing) { Data = json ? [Document(exitCode, standing, report).ToText(ReportJson.Options)] : [.. Lines(report).Select(ReportText.Visible)], Quiet = json };
        }

        // The checks stand at the head, where a reader starts, and the line it ends on counts what they failed by.
        var causes = Causes(report).ToList();

        return new CommandOutcome(exitCode, $"{ReportText.Commit(reading.Commit)}: {ReportText.Counted(causes.Count, "cause")} in {ReportText.Counted(reading.Red.Count, "red check")}")
        {
            Data = [.. new[] { standing, string.Empty }.Concat(causes.SelectMany(cause => cause.Append(string.Empty))).Concat(Lines(report)).Select(ReportText.Visible)],
        };
    }

    /// <summary>One item, as its digest's document holds it.</summary>
    /// <param name="item">The item.</param>
    /// <param name="json">Whether to write it in the command's one JSON document.</param>
    public static CommandOutcome Render(CiFailureItem item, bool json)
    {
        ArgumentNullException.ThrowIfNull(item);

        var said = $"{item.Name}, whole";
        var document = Document(HarnessExit.Success, said, null);
        document["item"] = item.Item.Copy();

        return CommandOutcome.Ok(said) with { Data = [(json ? document : item.Item).ToText(ReportJson.Options)], Quiet = true };
    }

    /// <summary>The document the command answers with where it stops before it reads anything: its own, holding nothing.</summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary) => Document(exitCode, summary, null).ToText(ReportJson.Options);

    /// <summary>How many of the checks came to what, those of none left out.</summary>
    private static IEnumerable<string> Counts(CiChecksReading reading)
    {
        (int Count, string Said)[] counts =
        [
            (reading.Checks.Count(check => check.State == CiCheckState.Red), "red"),
            (reading.Checks.Count(check => check.State == CiCheckState.Green), "green"),
            (reading.Pending.Count, "still to end"),
            (reading.Unsettled.Count, "ended neither green nor red"),
        ];

        return counts.Where(one => one.Count > 0).Select(one => $"{one.Count.ToString(CultureInfo.InvariantCulture)} {one.Said}");
    }

    /// <summary>
    /// What the red checks failed by, each cause once as the lines that say it: a test that failed, whatever the rows of it and
    /// the jobs it failed in; the errors of the jobs no test of which failed, those met in the same jobs together; and each red
    /// job neither says, by what its step says itself, or else the last it printed.
    /// </summary>
    private static IEnumerable<IReadOnlyList<string>> Causes(CiFailuresReport report)
    {
        // Where no place of a failure is known, what the test said stands for one: all it said, on whichever machine, so a row that
        // failed otherwise is a cause of its own.
        var said = report.Failures
            .Where(failure => failure is { Test: not null, At: null })
            .GroupBy(failure => (failure.Test, failure.Outcome))
            .ToDictionary(test => test.Key, test => string.Join('\0', test.Select(failure => FailureWords.AnyMachines(failure.Message ?? string.Empty)).Distinct(StringComparer.Ordinal)));

        foreach (var rows in report.Failures.Where(failure => failure.Test is not null).GroupBy(failure => (Method: MethodOf(failure.Test!), failure.Outcome, Place: failure.At ?? said[(failure.Test, failure.Outcome)])))
        {
            yield return [.. OfATest(report, [.. rows])];
        }

        foreach (var errors in report.Failures.Where(failure => failure.Test is null).GroupBy(failure => string.Join(' ', failure.In.Select(one => one.Job.ToString(CultureInfo.InvariantCulture)))))
        {
            yield return [.. OfJobs(report, [.. errors])];
        }

        // A job said by its failures alone is not said again; one with more to say of it, or with nothing else, is.
        var named = report.Failures.SelectMany(failure => failure.In).Select(one => one.Job).ToHashSet();

        foreach (var (at, job) in report.Jobs.Index().Where(one => !named.Contains(one.Index) || one.Item.Check.Overran || one.Item.Check.Unread is not null))
        {
            var why = job.SaidWhy.Count > 0 ? job.SaidWhy : job.LastLines;

            yield return [Said(job), .. why.Select(line => $"  {line}"), .. job.Check.Unread is { } unread ? [$"  {unread}"] : Array.Empty<string>()];
        }
    }

    /// <summary>
    /// The rows of one test that failed alike at one place: the first of them with its message and every job that said the same,
    /// then the others, those that said the same together, with what no job before them said (<see cref="FailureWords.More"/>), and how many more rows there are,
    /// with the item each is read whole by.
    /// </summary>
    private static IEnumerable<string> OfATest(CiFailuresReport report, IReadOnlyList<CiFailure> failures)
    {
        var first = failures[0];
        var shown = failures.Where(failure => failure.Test == first.Test).ToList();
        var others = failures.Where(failure => failure.Test != first.Test).ToList();
        var rows = others.Select(failure => failure.Test).Distinct(StringComparer.Ordinal).Count();
        var words = new FailureWords();

        yield return $"{first.Test} {first.Outcome}{(first.At is { } at ? $" at {at}" : string.Empty)}{(rows > 0 ? $", and so did {ReportText.Counted(rows, "other row")} of it" : string.Empty)}";

        foreach (var line in first.Message is { } message ? words.Of(message) : [])
        {
            yield return $"  {line}";
        }

        // The machines that said the same stand together, whichever of them is first: none is named beside words it did not say.
        var alike = shown.GroupBy(failure => failure.Message is { } its ? FailureWords.AnyMachines(its) : null).Select(same => same.ToList()).ToList();

        if (rows == 0 || alike.Count > 1)
        {
            yield return $"  in {In(report, alike[0].SelectMany(failure => failure.In).Select(one => one.Job))}{Items(report, alike[0])}";
        }

        foreach (var same in alike.Skip(1))
        {
            var more = same[0].Message is { } its ? words.More(its) : [];

            yield return $"  in {In(report, same.SelectMany(failure => failure.In).Select(one => one.Job))}{Items(report, same)} {(more.Count > 0 ? "also:" : "less of the same")}";

            foreach (var line in more)
            {
                yield return $"    {line}";
            }
        }

        if (rows > 0)
        {
            yield return $"  in {In(report, failures.SelectMany(failure => failure.In).Select(one => one.Job).Distinct())}{Items(report, failures)}";
        }
    }

    /// <summary>The errors met in the same jobs, under them, each with its place and its item.</summary>
    private static IEnumerable<string> OfJobs(CiFailuresReport report, IReadOnlyList<CiFailure> errors)
    {
        var jobs = errors[0].In.Select(one => one.Job).ToList();
        var steps = jobs.Select(job => report.Jobs[job].Check.Step).Distinct().ToList();

        yield return $"{In(report, jobs)}{(steps is [{ } step] ? $" in {(jobs.Count > 1 ? "their" : "its")} step '{step}'" : string.Empty)}:";

        foreach (var error in errors)
        {
            var lines = new FailureWords().Of(error.Message ?? error.Outcome);

            for (var at = 0; at < lines.Count; at++)
            {
                yield return $"  {lines[at]}{(at < lines.Count - 1 ? string.Empty : $"{(error.At is { } place ? $" at {place}" : string.Empty)}{Items(report, [error])}")}";
            }
        }
    }

    /// <summary>A test's name with no arguments: what every row of one theory shares.</summary>
    private static string MethodOf(string test) => test.IndexOf('(', StringComparison.Ordinal) is var at and > 0 ? test[..at] : test;

    /// <summary>
    /// The names of <paramref name="jobs"/>, those that differ only in what they end with in brackets - a matrix's - said
    /// together: <c>test (linux | windows)</c>.
    /// </summary>
    private static string In(CiFailuresReport report, IEnumerable<int> jobs)
        => string.Join(", ", jobs
            .Select(job => report.Jobs[job].Check.Check.Name)
            .Select(name => name.EndsWith(')') && name.LastIndexOf(" (", StringComparison.Ordinal) is var at and > 0 ? (Head: name[..at], Of: name[(at + 2)..^1]) : (Head: name, Of: null))
            .GroupBy(name => (name.Head, Matrix: name.Of is not null))
            .Select(names => names.Key.Matrix ? $"{names.Key.Head} ({string.Join(" | ", names.Select(name => name.Of))})" : names.Key.Head));

    /// <summary>
    /// The item each of <paramref name="failures"/> is read whole by, in the first job it was met in, those of one job in a run
    /// together: <c> [162028868/f1-f42]</c>; nothing where no job of theirs has a number.
    /// </summary>
    private static string Items(CiFailuresReport report, IReadOnlyList<CiFailure> failures)
    {
        var items = failures
            .Select(failure => failure.In.Select(one => (Id: report.Jobs[one.Job].Id, one.Item)).FirstOrDefault(one => one.Id is not null))
            .Where(one => one.Id is not null)
            .GroupBy(one => one.Id!.Value)
            .Select(ofJob => $"{ofJob.Key.ToString(CultureInfo.InvariantCulture)}/{Runs([.. ofJob.Select(one => ResultDigest.ItemIds.Read(one.Item)!.Value).Order()])}")
            .ToList();

        return items.Count == 0 ? string.Empty : $" [{string.Join(", ", items)}]";
    }

    /// <summary>Items in their order, each run of numbers one after another by its first and its last.</summary>
    private static string Runs(IReadOnlyList<(char Kind, int At)> items)
    {
        var said = new List<string>();

        for (var from = 0; from < items.Count;)
        {
            var to = from;

            while (to + 1 < items.Count && items[to + 1] == (items[to].Kind, items[to].At + 1))
            {
                to++;
            }

            said.Add(to == from ? Named(items[from]) : $"{Named(items[from])}-{Named(items[to])}");
            from = to + 1;
        }

        return string.Join(',', said);

        static string Named((char Kind, int At) item) => $"{item.Kind}{(item.At + 1).ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>What follows the causes: the checks that ended neither way, where the logs are, and how one item is read whole.</summary>
    private static IEnumerable<string> Lines(CiFailuresReport report)
    {
        if (report.Reading.Unsettled.Count > 0)
        {
            yield return $"ended neither green nor red: {string.Join(", ", report.Reading.Unsettled.Select(check => $"{check.Name} ({check.Conclusion})"))}";
        }

        if (report.Jobs.FirstOrDefault(job => job.Log is not null) is { Log: { } log })
        {
            yield return $"logs, whole, each by its job's number: {Path.GetDirectoryName(log)}";
        }

        if (report.Failures.SelectMany(failure => failure.In).Select(one => (Id: report.Jobs[one.Job].Id, one.Item)).FirstOrDefault(one => one.Id is not null) is { Id: { } number, Item: var of })
        {
            yield return $"one item whole: {ToolPackage.Command} {CiFailuresService.CommandName} --item {Item(number, of)}";
        }
    }

    /// <summary>A red job as one line: its name, the step it failed in, what it came to and the number its log is kept by, or its page.</summary>
    private static string Said(CiFailedJob job)
    {
        var step = job.Check.Step is { } name ? $" in its step '{name}'" : string.Empty;
        var why = job.Check.Overran ? ", at or past its time budget: read it as a possible overrun" : string.Empty;
        var tests = job.FailedTests > 0 ? $", {ReportText.Counted(job.FailedTests, "failed test")}" : ", no failed test";
        var log = job.Log is null && job.Check.Check.Url is { Length: > 0 } url ? $"; {url}" : job.Id is { } id ? $" [{id.ToString(CultureInfo.InvariantCulture)}]" : string.Empty;

        return $"red: {job.Check.Check.Name}{step}{tests}{why}{log}";
    }

    private static string Item(long job, string item) => $"{job.ToString(CultureInfo.InvariantCulture)}/{item}";

    /// <summary>The command's one document: the commit, how its checks stand, what failed and each red job; of no reading, none of them.</summary>
    private static JsonObject Document(int exitCode, string summary, CiFailuresReport? report)
        => new()
        {
            ["exitCode"] = exitCode,
            ["summary"] = summary,
            ["commit"] = report?.Reading.Commit,
            ["checks"] = report is null ? null : new JsonObject
            {
                ["all"] = report.Reading.Checks.Count,
                ["green"] = report.Reading.Checks.Count(check => check.State == CiCheckState.Green),
                ["red"] = report.Reading.Checks.Count(check => check.State == CiCheckState.Red),
                ["pending"] = Names(report.Reading.Pending),
                ["unsettled"] = Names(report.Reading.Unsettled),
            },
            ["failures"] = new JsonArray([.. (report?.Failures ?? []).Where(failure => failure.Outcome != CiFailure.Running).Select(failure => (JsonNode)new JsonObject
            {
                ["test"] = failure.Test,
                ["outcome"] = failure.Outcome,
                ["message"] = failure.Message,
                ["at"] = failure.At,
                ["in"] = InJson(report!, failure),
            })]),
            ["running"] = new JsonArray([.. (report?.Failures ?? []).Where(failure => failure.Outcome == CiFailure.Running).Select(still => (JsonNode)new JsonObject
            {
                ["message"] = still.Message,
                ["in"] = InJson(report!, still),
            })]),
            ["jobs"] = new JsonArray([.. (report?.Jobs ?? []).Select(job => (JsonNode)new JsonObject
            {
                ["name"] = job.Check.Check.Name,
                ["id"] = job.Id,
                ["workflow"] = job.Check.Workflow,
                ["step"] = job.Check.Step,
                ["leg"] = job.Check.Leg,
                ["overran"] = job.Check.Overran,
                ["failedTests"] = job.FailedTests,
                ["lastLines"] = new JsonArray([.. job.LastLines.Select(line => (JsonNode?)line)]),
                ["url"] = job.Check.Check.Url,
                ["log"] = job.Log,
                ["unread"] = job.Check.Unread,
            })]),
            ["item"] = null,
        };

    private static JsonArray InJson(CiFailuresReport report, CiFailure failure) => new([.. failure.In.Select(one => (JsonNode)new JsonObject
    {
        ["job"] = report.Jobs[one.Job].Check.Check.Name,
        ["item"] = report.Jobs[one.Job].Id is { } id ? Item(id, one.Item) : null,
    })]);

    private static JsonArray Names(IReadOnlyList<CiCheck> checks) => new([.. checks.Select(check => (JsonNode?)check.Name)]);
}
