using System.Text.Json;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Packages;

/// <summary>Turns how a tree's packages stand into what <c>prebuild --dry-run</c> prints.</summary>
public static class PrebuildReports
{
    /// <summary>What <c>prebuild --dry-run</c> reports: success where nothing is in the way of any project's packages, else the first one's code.</summary>
    /// <param name="report">How they stand.</param>
    /// <param name="json">Whether the answer is a document rather than lines.</param>
    public static CommandOutcome Render(PackagesReport report, bool json)
    {
        ArgumentNullException.ThrowIfNull(report);

        var exitCode = report.Projects.FirstOrDefault(project => project.State == PackagesState.Impossible)?.ExitCode ?? HarnessExit.Success;
        var summary = Summary(report);

        if (json)
        {
            return new CommandOutcome(exitCode, summary) { Data = [JsonSerializer.Serialize(Document(report), ReportJson.Options)], Quiet = true };
        }

        var width = report.Projects.Count == 0 ? 0 : report.Projects.Max(project => StateName(project.State).Length);

        return new CommandOutcome(exitCode, summary, [.. report.Projects.Select(project =>
            $"{StateName(project.State).PadRight(width)}  {project.Project}, by {project.Manager}{(project.Version is { } version ? $" {version}" : string.Empty)}: {project.Why}"
            + (project.Command is { } command ? $": {command}" : string.Empty))]);
    }

    /// <summary>The document it answers with where it stops before it looks: its own, naming no project.</summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, JsonDepth.ToNode(Document(new([])), ReportJson.Options)!.AsObject());

    private static object Document(PackagesReport report) => new
    {
        Projects = report.Projects.Select(project => new
        {
            project.Project,
            project.Manager,
            project.Version,
            State = StateName(project.State),
            project.Why,
            project.Command,
            project.Key,
        }),
    };

    private static string StateName(PackagesState state) => state switch
    {
        PackagesState.Done => "done",
        PackagesState.Due => "due",
        _ => "cannot be done",
    };

    private static string Summary(PackagesReport report)
        => report.Projects.Count == 0
            ? "no project here needs packages"
            : string.Join(", ", report.Projects.GroupBy(project => project.State).OrderBy(group => group.Key).Select(group => $"{group.Count()} {StateName(group.Key)}"))
                + $" of {ReportText.Counted(report.Projects.Count, "project")} with packages; --dry-run installed nothing";
}
