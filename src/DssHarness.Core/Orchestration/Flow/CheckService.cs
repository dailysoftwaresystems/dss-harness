using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a look at a repository's readiness found, over every workflow looked at.</summary>
/// <param name="Workflows">The workflows looked at, in the order declared.</param>
/// <param name="Findings">Every finding, in the order a run's start weighs them; one two workflows share stands once for each.</param>
/// <param name="Took">How long the look took.</param>
public sealed record ReadinessReport(IReadOnlyList<string> Workflows, IReadOnlyList<ReadinessFinding> Findings, TimeSpan Took)
{
    /// <summary>The workflow cache, where a workflow uses a remote one and the look may have fetched it there; null where nothing was written.</summary>
    public string? Cache { get; init; }
}

/// <summary>
/// <c>check</c>: whether this repository is ready to start a run, and everything that is missing where it is not. It asks what a
/// run's start asks (<see cref="RunReadiness"/>), pays nothing, and changes nothing of the repository, this machine or a remote - but for a remote workflow one uses, which is fetched into the workflow cache where it is not there, and said.
/// </summary>
/// <param name="contextLoader">Reads the repository and its configuration.</param>
/// <param name="platform">Tells a worktree from the main checkout.</param>
/// <param name="validation">Checks each workflow, as a start does.</param>
/// <param name="readiness">Asks what a start asks.</param>
/// <param name="copies">Says how the files stand of a workflow this tool ships.</param>
/// <param name="clock">Measures the look.</param>
public sealed class CheckService(
    IHarnessContextLoader contextLoader,
    IHostPlatform platform,
    IWorkflowValidationService validation,
    RunReadiness readiness,
    ShippedCopiesUpdate copies,
    TimeProvider clock) : IUseCase
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "check";

    /// <summary>Looks at the repository <paramref name="startDirectory"/> is in.</summary>
    /// <param name="startDirectory">A directory inside the repository.</param>
    /// <param name="named">The one workflow to look at; null for every one the configuration declares.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">The directory is in no repository that can be read, or <paramref name="named"/> is declared nowhere (<see cref="HarnessExit.UsageError"/>).</exception>
    public async Task<ReadinessReport> CheckAsync(string startDirectory, string? named, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);

        var began = clock.GetTimestamp();
        var findings = new List<ReadinessFinding>();
        string? cache = null;
        HarnessContext context;

        try
        {
            context = await MainTree.LoadAsync(contextLoader, platform, startDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (ConfigException unread)
        {
            return Ended([new(ReadinessChecks.Repository, ReadinessKind.Fault, HarnessExit.ConfigInvalid, unread.Message.TrimEnd('.')) { File = HarnessLayout.ConfigFileRelative }], []);
        }

        IReadOnlyList<string> workflows = named is null ? context.Config.Workflows ?? [] : [named];

        if (workflows.Count == 0)
        {
            findings.Add(new(ReadinessChecks.Workflow, ReadinessKind.Fault, HarnessExit.Refused, WorkflowValidationReports.NoneDeclared.TrimEnd('.')) { File = HarnessLayout.ConfigFileRelative });
        }

        var held = new List<WorkflowCheck>();

        // One at a time, as a start asks for its own: what stops the look at one says nothing of the next.
        foreach (var workflow in workflows)
        {
            try
            {
                var report = await validation.CheckAsync(context.Layout.RepositoryRoot, workflow, cancellationToken).ConfigureAwait(false);
                var check = report.Workflows[0];

                cache = check.ResolvedRemote ? report.Cache ?? cache : cache;

                findings.AddRange(RunReadiness.OfWorkflow(check));
                findings.AddRange(copies.Told(report).Where(copy => copy.Said is not null).Select(copy => new ReadinessFinding(ReadinessChecks.SetUp, ReadinessKind.Warning, 0, copy.Said!.TrimEnd('.')) { Workflow = workflow }));

                if (check.Definition is not null)
                {
                    held.Add(check);
                }
            }
            catch (HarnessException unchecked_) when (unchecked_.ExitCode != HarnessExit.UsageError && KnownCauses.Answerable(unchecked_))
            {
                findings.Add(Stopped(unchecked_, workflow));
            }
        }

        findings.AddRange(await readiness.OfSetUpAsync(context, cancellationToken).ConfigureAwait(false));

        foreach (var check in held)
        {
            try
            {
                findings.AddRange((await readiness.OfStartAsync(context, check, given: null, run: null, cancellationToken).ConfigureAwait(false)).Findings);
            }
            catch (HarnessException stopped) when (KnownCauses.Answerable(stopped))
            {
                findings.Add(Stopped(stopped, check.Name));
            }
        }

        return Ended(findings, workflows);

        ReadinessReport Ended(IReadOnlyList<ReadinessFinding> found, IReadOnlyList<string> looked) => new(looked, found, clock.GetElapsedTime(began)) { Cache = cache };

        // What ends the look ends a start at the same place, in the same words.
        static ReadinessFinding Stopped(HarnessException by, string workflow) => new(ReadinessChecks.Workflow, ReadinessKind.Fault, by.ExitCode, by.Message.TrimEnd('.')) { Workflow = workflow };
    }
}

/// <summary>Renders what <see cref="CheckService"/> found, as lines or as one document.</summary>
public static class ReadinessReports
{
    /// <summary>What <c>check</c> answers with: the code of the first fault, <see cref="HarnessExit.Incomplete"/> where something could not be told and nothing is a fault, and 0 where the repository is ready.</summary>
    /// <param name="report">What was found.</param>
    /// <param name="json">Whether to write one JSON document in place of lines.</param>
    public static CommandOutcome Render(ReadinessReport report, bool json)
    {
        ArgumentNullException.ThrowIfNull(report);

        var found = Joined(report.Findings);
        var fault = found.FirstOrDefault(entry => entry.Finding.Kind == ReadinessKind.Fault).Finding;
        var unknown = found.Any(entry => entry.Finding.Kind == ReadinessKind.Unknown);
        var answer = fault is not null ? "not ready" : unknown ? "not known" : "ready";
        var exit = fault?.Code ?? (unknown ? HarnessExit.Incomplete : HarnessExit.Success);
        var counted = Enum.GetValues<ReadinessKind>()
            .Select(kind => (Kind: kind, Count: found.Count(entry => entry.Finding.Kind == kind)))
            .Where(of => of.Count > 0)
            .Select(of => of.Kind switch
            {
                ReadinessKind.Fault => ReportText.Counted(of.Count, "fault"),
                ReadinessKind.Warning => ReportText.Counted(of.Count, "warning"),
                _ => $"{of.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)} {ReadinessFinding.KindSaid(of.Kind)}",
            })
            .ToList();
        var of = report.Workflows.Count == 0 ? "a run" : $"a run of {ReportText.Listed(report.Workflows.Select(name => $"'{name}'"), "or")}";
        var summary = $"{answer}: {(fault is not null ? $"{of} would not start, or would stop" : unknown ? $"whether {of} would stop could not all be told" : $"{of} can start")}"
            + $"{(counted.Count == 0 ? string.Empty : $" ({string.Join(", ", counted)})")}. {NotLookedAt} Nothing was changed{(report.Cache is { } cache ? $", but that {WorkflowValidationService.CacheSaid(cache)}" : string.Empty)}.";

        return new CommandOutcome(exit, summary, json ? null : [.. found.Select(Line)])
        {
            Data = json ? [Document(exit, summary, answer, report).ToText(ReportJson.Options)] : [],
            Quiet = json && exit == HarnessExit.Success,
        };
    }

    /// <summary>What the look leaves out, said on every answer: a run's legs may still stop at one of these.</summary>
    internal const string NotLookedAt = "Not looked at: the legs' machines, their programs, the isolation and the room there.";

    /// <summary>The document <c>check</c> answers with where it stops before it looked at anything.</summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary) => ReportJson.Stopped(exitCode, summary, Document(exitCode, summary, answer: null, report: null, bare: true));

    /// <summary>Each finding once, with every workflow it stands for: the checkout's and the machine's are every workflow's.</summary>
    private static IReadOnlyList<(ReadinessFinding Finding, IReadOnlyList<string> Workflows)> Joined(IReadOnlyList<ReadinessFinding> findings)
        => [.. findings
            .GroupBy(finding => (finding.Check, finding.Kind, finding.Code, finding.What, finding.Command, finding.File))
            .Select(same => (same.First(), (IReadOnlyList<string>)[.. same.Select(finding => finding.Workflow).OfType<string>().Distinct(StringComparer.Ordinal)]))];

    private static string Line((ReadinessFinding Finding, IReadOnlyList<string> Workflows) entry)
        => entry.Workflows is [_, _, ..]
            ? entry.Finding.LineOf($"workflows {ReportText.Listed(entry.Workflows.Select(name => $"'{name}'"), "and")}: ")
            : entry.Finding.Line;

    private static JsonObject Document(int exitCode, string summary, string? answer, ReadinessReport? report, bool bare = false)
    {
        var document = bare ? [] : new JsonObject { ["exitCode"] = exitCode, ["summary"] = summary };

        document["answer"] = answer;
        document["workflows"] = report is null ? null : Names(report.Workflows);
        document["findings"] = report is null ? null : new JsonArray([.. Joined(report.Findings).Select(entry => (JsonNode)new JsonObject
        {
            ["check"] = entry.Finding.Check,
            ["kind"] = ReadinessFinding.KindSaid(entry.Finding.Kind),
            ["code"] = entry.Finding.Code,
            ["workflows"] = Names(entry.Workflows),
            ["steps"] = Names(entry.Finding.Steps),
            ["file"] = entry.Finding.File,
            ["what"] = entry.Finding.What,
            ["command"] = entry.Finding.Command,
        })]);
        document["milliseconds"] = report is null ? null : (long)report.Took.TotalMilliseconds;

        return document;

        static JsonArray Names(IEnumerable<string> names) => new([.. names.Select(name => (JsonNode)name!)]);
    }
}
