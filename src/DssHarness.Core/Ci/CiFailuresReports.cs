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

        return new CommandOutcome(exitCode, standing)
        {
            Data = json ? [Document(exitCode, standing, report).ToText(ReportJson.Options)] : [.. Lines(report).Select(ReportText.Visible)],
            Quiet = json,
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

    private static IEnumerable<string> Lines(CiFailuresReport report)
    {
        // A test's failures together, each message after the one before it: what they share is told once.
        foreach (var failures in report.Failures.GroupBy(failure => failure.Test is { } test ? $"{test} {failure.Outcome}" : null).SelectMany(OfOneTest))
        {
            var words = new FailureWords();

            if (failures[0].Test is { } test)
            {
                yield return $"{test} {failures[0].Outcome}";
            }

            foreach (var failure in failures)
            {
                foreach (var line in failure.Message is { } message ? words.Of(message) : [])
                {
                    yield return $"  {line}";
                }

                if (failure.At is { } at)
                {
                    yield return $"  at {at}";
                }

                foreach (var (job, item) in failure.In)
                {
                    yield return $"  in {report.Jobs[job].Check.Check.Name}{(report.Jobs[job].Id is { } id ? $" [{Item(id, item)}]" : string.Empty)}";
                }
            }

            yield return string.Empty;
        }

        // A job said by its failed tests alone is not said again; one with more to say of it, or with nothing else, is.
        foreach (var job in report.Jobs.Where(job => job.FailedTests == 0 || job.Check.Overran || job.Check.Unread is not null))
        {
            yield return Said(job);

            foreach (var line in job.LastLines)
            {
                yield return $"  {line}";
            }

            if (job.Check.Unread is { } unread)
            {
                yield return $"  {unread}";
            }
        }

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
            yield return $"more of one: {ToolPackage.Command} {CiFailuresService.CommandName} --item {Item(number, of)}";
        }
    }

    /// <summary>The failures of one test as one; each error no test said alone, for no two of them are one thing's.</summary>
    private static IEnumerable<IReadOnlyList<CiFailure>> OfOneTest(IGrouping<string?, CiFailure> failures)
        => failures.Key is null ? failures.Select(failure => (IReadOnlyList<CiFailure>)[failure]) : [[.. failures]];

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
            ["failures"] = new JsonArray([.. (report?.Failures ?? []).Select(failure => (JsonNode)new JsonObject
            {
                ["test"] = failure.Test,
                ["outcome"] = failure.Outcome,
                ["message"] = failure.Message,
                ["at"] = failure.At,
                ["in"] = new JsonArray([.. failure.In.Select(one => (JsonNode)new JsonObject
                {
                    ["job"] = report!.Jobs[one.Job].Check.Check.Name,
                    ["item"] = report.Jobs[one.Job].Id is { } id ? Item(id, one.Item) : null,
                })]),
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

    private static JsonArray Names(IReadOnlyList<CiCheck> checks) => new([.. checks.Select(check => (JsonNode?)check.Name)]);
}
