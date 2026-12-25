using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.SetUps;

/// <summary>Turns what <c>up &lt;name&gt;</c> or <c>down &lt;name&gt;</c> ran into what the command prints.</summary>
/// <remarks>
/// Each command's own output streamed as it ran, so the text answer is one line saying how each ended. Under
/// <c>--json</c> the document is written alone on standard output, the commands' output having gone to standard error
/// with every other line the command said. It has one shape on every exit (<see cref="Members"/>): what ran and what did
/// not, filled where the commands ran, empty where the command stopped before any could.
/// </remarks>
public static class SetUpReports
{
    private static readonly JsonSerializerOptions JsonOptions = ReportJson.Options;

    /// <summary>
    /// What the command reports: success where every command ran and exited zero, and <see cref="HarnessExit.CommandFailed"/>
    /// where one exited otherwise - each command that ran with how it exited, then those not run; and where the commands
    /// stopped before one could exit of itself (<see cref="SetUpReport.Stop"/>), the code and the line that stop names,
    /// the document carrying both before what ran and what did not, and the place that stopped them carried on the answer
    /// where one did (<see cref="SetUpStop.Outcome"/>). Where a line of a <c>down</c> could not be told, or a process slot a
    /// command of it held given back - or, for an <c>up</c>, what a command that exited other than 0 then met giving back its
    /// slot, or telling a line it printed or its warning where a place is among it, or a line of one that could not be told
    /// before a stop ended it (<see cref="SetUpReport.Unsaid"/>) - the answer
    /// says each thing met after what ran, a place first, whatever that came to, and ends 70 where a defect is among them
    /// (<see cref="Unsaid"/>), the document carrying its code and its line as it does a stop's.
    /// </summary>
    /// <param name="report">What ran.</param>
    /// <param name="json">Whether the answer is a document rather than a line.</param>
    public static CommandOutcome Render(SetUpReport report, bool json)
    {
        ArgumentNullException.ThrowIfNull(report);

        var outcome = report.Stop?.Outcome() ?? Ended(report);

        if (report.Unsaid is { } unsaid)
        {
            outcome = Unsaid(outcome, unsaid);
        }

        if (!json)
        {
            return outcome;
        }

        var members = Members(report, report.Direction);

        return outcome with
        {
            Data = [report is { Stop: null, Unsaid: null } ? members.ToJsonString(JsonOptions) : ReportJson.Stopped(outcome.ExitCode, outcome.Message, members)],
            Quiet = true,
        };
    }

    /// <summary>What commands that each exited of itself come to: each that ran with how it exited, then those not run.</summary>
    private static CommandOutcome Ended(SetUpReport report)
    {
        var key = SetUpService.CommandName(report.Direction);
        var ended = $"'{report.Name}'{SetUpValues.Said(report.Inputs)} {key}: {string.Join(", then ", report.Ran.Select(ran => ran.ToString()))}"
            + (report.NotRun.Count == 0 ? string.Empty : $"; {string.Join(", ", report.NotRun.Select(CommandList.Said))} {(report.NotRun.Count == 1 ? "was" : "were")} not run");

        return report.Succeeded ? CommandOutcome.Ok(ended) : CommandOutcome.Failed(HarnessExit.CommandFailed, ended);
    }

    /// <summary>
    /// <paramref name="ended"/> where a line of the commands could not be told, or a process slot of one given back, for
    /// <paramref name="why"/> - one thing, or several met together, each read by what it is (<see cref="KnownCauses.MeaningAmong"/>),
    /// never by the type they were raised together as: its words first, then that and why (<see cref="KnownCauses.Then"/>).
    /// A defect among it ends in <see cref="HarnessExit.InternalError"/> whatever the commands came to - a stop, a failure,
    /// success - and whatever it was met beside, a place among them, for a defect is never hidden behind another end. Else an
    /// end of its own code keeps it; commands that all exited 0 end in the failure's - <see cref="HarnessExit.FileFailed"/>
    /// for an output, or a record, that failed (<see cref="KnownCauses.UnplacedCode"/>), however many did; what it means for
    /// anything else; a place's end, whatever failure it was met beside, made by its one owner (<see cref="KnownCauses.AfterTheEnd"/>)
    /// - never in success, for what they printed, or what the slot's record holds, was lost.
    /// </summary>
    private static CommandOutcome Unsaid(CommandOutcome ended, Exception why)
    {
        var meaning = KnownCauses.MeaningAmong(why);

        return meaning is { Defect: false, Untold: not null } ? KnownCauses.AfterTheEnd(ended, why, byThePlace: false)
            : ended with
            {
                ExitCode = ended.Succeeded || meaning.Defect ? meaning.ExitCode : ended.ExitCode,
                Message = KnownCauses.Then(ended.Message, $"a line of it could not be told, or a process slot of it given back: {meaning.Message}"),
            };
    }

    /// <summary>
    /// The document the command answers with where it stops before running a command - a name nobody declared, a
    /// platform it names no command for, a program it may not start: the code it exits with and the line it ends on, then
    /// the members of its one document, which direction it was asked to run and nothing run.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="direction">Up or down.</param>
    public static string Stopped(int exitCode, string summary, SetUpDirection direction)
        => ReportJson.Stopped(exitCode, summary, Members(report: null, direction));

    /// <summary>
    /// The document the command answers with where what it raised as it came ended the commands part way - a line of an
    /// <c>up</c> that could not be told, or what a <c>down</c> raised with what bringing it down had met beside it
    /// (<see cref="SetUpReport.Unsaid"/>), which the line it ends on says: the code it exits with and that line, then what
    /// <paramref name="report"/> says ran before it and was not run - what those brought up stays up - as every other end
    /// of the commands says it.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="report">What ran before it was raised.</param>
    internal static string Stopped(int exitCode, string summary, SetUpReport report)
        => ReportJson.Stopped(exitCode, summary, Members(report, report.Direction));

    /// <summary>
    /// The members of <c>up</c>'s and <c>down</c>'s one document under <c>--json</c>, in their order: the direction, the
    /// set-up, its inputs' values, the platform and the tree root; each command that ran, in turn, as its words - a list,
    /// as the file writes it - with its exit code (null where it was stopped before it exited) and how long it took; then
    /// the words of each not run. Of no report - the command stopped before any command could run - the set-up, its
    /// inputs, the platform and the root are null, and nothing ran or was left.
    /// </summary>
    private static JsonObject Members(SetUpReport? report, SetUpDirection direction) => new()
    {
        ["direction"] = SetUpService.CommandName(direction),
        ["name"] = report?.Name,
        ["inputs"] = report is null ? null : JsonSerializer.SerializeToNode(report.Inputs, JsonOptions),
        ["platform"] = report?.Platform,
        ["directory"] = report?.Directory,
        ["ran"] = new JsonArray([.. (report?.Ran ?? []).Select(ran => new JsonObject
        {
            ["command"] = JsonSerializer.SerializeToNode(ran.Command, JsonOptions),
            ["exitCode"] = ran.ExitCode,
            ["durationSeconds"] = LedgerReport.Seconds(ran.Duration),
        })]),
        ["notRun"] = JsonSerializer.SerializeToNode(report?.NotRun ?? [], JsonOptions),
    };
}
