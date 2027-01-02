using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What a step says a problem it reports is part of (<see cref="FlowPreExistingReport.BelongsTo"/>). The step is shown the run's open problems as it gives its answer, once an attempt, and names one of them or none.
/// One at a place the problem it names stands at joins it, and no agent is asked. One at any other place is handed to the agent that triaged the problem named, which takes it or gives it back
/// with its reason: its answer is that issue's triage either way.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>
    /// What <paramref name="answer"/>, <paramref name="reporter"/>'s, leaves unsaid of the problems it reports: one that names a problem that is not open, or, once an attempt, one that names none where the
    /// run holds problems the step was not shown. Each says every open one, with its title and where it is. Empty where the step reports none, and where the run holds none open.
    /// </summary>
    /// <param name="reporter">A step that reports issues.</param>
    /// <param name="answer">Its answer, not taken yet.</param>
    private List<string> BelongingRefusals(FlowInstance reporter, JsonNode answer)
    {
        // A schema that has no such member is asked for none.
        if (reporter.Step.OnPreExisting is null
            || answer["preExisting"] is not JsonArray given
            || !given.OfType<JsonObject>().Any(issue => issue.ContainsKey("belongsTo"))
            || FlowPreExistingReport.In(answer) is not { Count: > 0 } reported)
        {
            return [];
        }

        var astray = reported.Where(issue => issue.BelongsTo is { } named && OpenProblem(named) is null).ToList();
        var shown = reporter.ShownOpenIn == reporter.Attempt;

        if (astray.Count == 0 && (shown || reported.All(issue => issue.BelongsTo is not null)))
        {
            return [];
        }

        var open = OpenProblems();

        if (astray.Count == 0 && open.Count == 0)
        {
            return [];
        }

        reporter.ShownOpenIn = reporter.Attempt;
        var said = open.Count == 0
            ? "The run holds no open problem: belongsTo is none."
            : $"The open problems of older code this run holds:\n{string.Join('\n', open.Select(each => $"{each.Spelling}: {TitleOf(each)} ({string.Join(", ", PlacesOf(each))})"))}\n"
                + "In belongsTo, give the id of the one whose code decides yours too, or whose cause is yours; none where there is none.";

        return
        [
            .. astray.Select(issue => $"$.output.preExisting: '{issue.Title}' belongs to '{issue.BelongsTo}', which is no open problem of this run. {said}"),
            .. astray.Count > 0 ? [] : new[] { $"$.output.preExisting: say of each problem whether it is part of one that is open. {said}" },
        ];
    }

    /// <summary>The problems of older code the run may yet mend that are part of no other, in the order they were met.</summary>
    private List<FlowInstance> OpenProblems()
    {
        _ = IssuesUndecided();
        return [.. Work.Each(_undecided).Where(StandsByItself).OrderBy(triage => triage.MadeAt)];
    }

    /// <summary>The open problem <paramref name="id"/> names; null where it names none.</summary>
    private FlowInstance? OpenProblem(string id)
        => HeldBySpelling(id) is { } triage && IsTriage(triage) && MayStillFix(triage) && StandsByItself(triage) ? triage : null;

    private static bool StandsByItself(FlowInstance triage) => !IsHandedBack(triage) && NamedIdOf(triage) is null && NamedIdIn(triage.Verdict) is null;

    /// <summary>
    /// The open problem the issue of <paramref name="triage"/> was reported as part of. Null for one that names none, for one whose problem is settled meanwhile, and for one triaged once already: a problem it
    /// was part of that ended without a fix never holds it again.
    /// </summary>
    /// <param name="triage">A triage not ended.</param>
    private FlowInstance? PartOf(FlowInstance triage)
        => triage is { Issue.BelongsTo: { } id, CheckedAlone: false, CheckedIn: null }
            && OpenProblem(id) is { } problem
            && problem.MadeAt < triage.MadeAt
            && ReferenceEquals(problem.Step, triage.Step)
            && _kept.OfReport(triage).JustBefore(triage) is null
                ? problem
                : null;

    /// <summary>The open problem the issue of <paramref name="triage"/> joins with no agent asked: the one it was reported as part of, where the two stand at one place.</summary>
    private FlowInstance? JoinedUnasked(FlowInstance triage)
        => PartOf(triage) is { } problem && PlacesOf(problem).Overlaps(PlacesOf(triage)) ? problem : null;

    /// <summary>The triage whose agent is asked of the issue of <paramref name="triage"/>, reported as part of a problem it triaged that stands elsewhere: the one whose visit checked that problem.</summary>
    private FlowInstance? AskedAsPartOf(FlowInstance triage)
        => PartOf(triage) is { } problem && !PlacesOf(problem).Overlaps(PlacesOf(triage))
            ? problem.CheckedIn is { } id && _instances.GetValueOrDefault(id) is { } visit ? visit : problem
            : null;

    /// <summary>The triage of the problem <paramref name="triage"/>'s issue was reported as part of, whose agent is to be asked of it and is at work still; null where there is none.</summary>
    private FlowInstance? ItsAgentWaitedFor(FlowInstance triage)
        => triage.Verdict is null && AskedAsPartOf(triage) is { Left: true, WaitingQuestion: null } visit ? visit : null;

    /// <summary>The places the problem of <paramref name="triage"/> stands at, as its issue is joined by them and an agent is told them: those it was reported at, and those its triage found.</summary>
    private static HashSet<string> PlacesOf(FlowInstance triage)
        => [.. FoundAt(triage), .. SitesOf(triage.Output).Select(site => site.Path)];

    /// <summary>The places the problem of <paramref name="triage"/> was reported at, and then those its triage found it at; the other places of its kind are <see cref="SitesOf"/>'s.</summary>
    private static IEnumerable<string> FoundAt(FlowInstance triage)
        => [.. (triage.Issue?.Where ?? string.Empty).Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), .. TextsOf(triage.Output?["where"])];

    /// <summary>Every place of the kind <paramref name="answer"/>, a triage's, says its issue is one place of (<c>kind.sites</c>); none where it says none.</summary>
    private static List<(string Path, string Symbol)> SitesOf(JsonNode? answer)
        => [.. (answer?["kind"]?["sites"] as JsonArray ?? []).Select(site => (Path: TextOf(site?["path"]) ?? string.Empty, Symbol: TextOf(site?["symbol"]) ?? string.Empty)).Where(site => site.Path.Length > 0)];

    /// <summary>
    /// What is missing of the kind in <paramref name="answer"/>, a triage's whose issue is mended or asked about: the first triage of a kind finds every place of it, so none is triaged, asked about and mended by
    /// itself later. Null where nothing is, and for an answer whose schema asks for none.
    /// </summary>
    private static string? KindRefusal(JsonNode? answer)
        => answer is not JsonObject given || !given.ContainsKey("kind") ? null
            : !Says(given["kind"]?["says"]) ? "kind.says names no kind"
            : SitesOf(given).Count == 0 ? "kind.sites is empty, and the place the issue was seen at is one"
            : given["kind"]?["searches"] is not JsonArray { Count: > 0 } ? "kind.searches names no search that looked for its other places"
            : null;

    /// <summary>The places of <paramref name="answer"/>'s kind, as a person or an agent is told them: each file with what stands there.</summary>
    private static string SitesSaid(JsonNode? answer)
        => string.Join("; ", SitesOf(answer).GroupBy(site => site.Path, StringComparer.Ordinal).Select(file => file.Any(site => site.Symbol.Length > 0) ? $"{file.Key} ({string.Join(", ", file.Select(site => site.Symbol).Where(symbol => symbol.Length > 0).Distinct(StringComparer.Ordinal))})" : file.Key));

    /// <summary>What <paramref name="triage"/>'s prompt says of the problem its issue was reported as part of; empty where its agent did not triage that one.</summary>
    private string PartOfSaid(FlowInstance triage)
        => AskedAsPartOf(triage) is not null && PartOf(triage) is { } problem
            ? $"You triaged '{problem.Spelling}' before: {TitleOf(problem)} ({string.Join(", ", PlacesOf(problem))}). The step that reports this issue says that it is part of that one, and it names another place. "
                + $"You know that problem, so you say whether it is. Where one mend at the root of '{problem.Spelling}' settles both, take it: the course is join, joins names '{problem.Spelling}', and why says what decides both. "
                + "Where it is not, give it back: give this issue the course it has by itself, and say first in why what makes it another problem."
            : string.Empty;

    /// <summary>The answer of a triage of <paramref name="issue"/> that joins the one <paramref name="problem"/> holds, by the word of the step that reported it and by its place.</summary>
    private static JsonObject JoinOf(FlowPreExistingReport issue, FlowInstance problem) => new()
    {
        ["course"] = JoinCourse,
        ["title"] = issue.Title,
        ["description"] = issue.Description,
        ["where"] = new JsonArray([.. issue.Where.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(place => (JsonNode)place)]),
        ["proof"] = new JsonObject { ["shows"] = issue.Evidence },
        ["blocks"] = issue.Blocks,
        ["critical"] = false,
        ["why"] = $"The step that reported it says that it is part of '{problem.Spelling}', and both are at one place: one mend settles both.",
        ["duplicates"] = string.Empty,
        ["joins"] = problem.Spelling,
    };
}
