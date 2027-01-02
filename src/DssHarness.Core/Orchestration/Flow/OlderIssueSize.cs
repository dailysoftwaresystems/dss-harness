using System.Text.Json.Nodes;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one place that says, from how large its triage judged the mend of an issue that was there before the run, whether the run mends it or asks a person: a small one is mended and nobody is asked; a medium and a
/// big one are asked about, and so is one its triage is not sure of, which is medium. One that stops a step is mended either way: a person is asked how, never whether. The triage judges the size; what follows from
/// it is decided here, never by an agent. It holds where the workflow has a step that mends small ones (<see cref="WorkflowStep.FromTriage"/>); in any other an issue goes the course its triage names.
/// </summary>
internal static class OlderIssueSize
{
    /// <summary>The member of a triage's <c>size</c> that says how large the mend is.</summary>
    public const string Member = "judged";

    /// <summary>The member of a triage's <c>size</c> that says why it is judged so.</summary>
    public const string Why = "why";

    /// <summary>One cause, in one place, mended in minutes to two hours, with nothing to measure first and nothing users see, no file format and no dependency changed.</summary>
    public const string Small = "small";

    /// <summary>Any that is not small and not big, and one its triage is not sure of.</summary>
    public const string Medium = "medium";

    /// <summary>A piece of work of its own.</summary>
    public const string Big = "big";

    /// <summary>The most working days a small mend costs a person: two hours of eight.</summary>
    public const decimal MostDays = 0.25m;

    /// <summary>The sizes, smallest first.</summary>
    public static readonly IReadOnlyList<string> All = [Small, Medium, Big];

    /// <summary>What <paramref name="answer"/>, a triage's, judges its mend; null where it judges none.</summary>
    /// <param name="answer">The triage's answer.</param>
    public static string? Of(JsonNode? answer) => (answer?["size"] as JsonObject)?[Member] is { } judged ? FlowCoordinator.TextOf(judged) ?? string.Empty : null;

    /// <summary>
    /// Whether <paramref name="answer"/>, a triage's that mends or asks, is of an issue a person is asked about for its size - also where the engine had it follow another's issue since
    /// (<see cref="FlowCoordinator.AnsweredItself"/>), whose decision then stands for it. One whose triage named another's issue itself judged none.
    /// </summary>
    /// <param name="answer">The triage's answer.</param>
    public static bool IsAsked(JsonNode? answer) => (FlowCoordinator.TextOf(answer?["course"]) is "fix" or "ask" || FlowCoordinator.TextOf(answer?[FlowCoordinator.AnsweredItself]) is not null) && Of(answer) is Medium or Big;

    /// <summary>The course <paramref name="answer"/>'s issue goes by the size of its mend: <c>fix</c> or <c>ask</c> for one its triage would mend or ask about, whichever it named; else the course it names.</summary>
    /// <param name="answer">The triage's answer.</param>
    public static string? CourseOf(JsonNode? answer)
        => FlowCoordinator.TextOf(answer?["course"]) is var course && course is not ("fix" or "ask") ? course
            : Of(answer) switch
            {
                Small => "fix",
                Medium or Big => "ask",
                _ => course,
            };

    /// <summary>Why the run cannot go by the size <paramref name="answer"/> judges of an issue it would mend or ask about; null where it can.</summary>
    /// <param name="answer">The triage's answer.</param>
    /// <param name="days">The working days its solution costs; null where it says none.</param>
    /// <param name="files">The files its solution touches, which are the paths its mend may write.</param>
    /// <param name="directories">Whether a path from the root names a directory of the run's start tree.</param>
    /// <param name="measures">Whether something must be measured before it is built.</param>
    public static string? Refusal(JsonNode? answer, decimal? days, IReadOnlyList<string> files, Func<string, bool> directories, bool measures)
        => Of(answer) switch
        {
            Small or Medium or Big when FlowCoordinator.TextOf(answer!["size"]![Why]) is not { Length: > 0 } => $"its size says {Of(answer)} and not why",
            Small when days > MostDays => $"its size says {Small} and its days are more than {MostDays.ToString(System.Globalization.CultureInfo.InvariantCulture)}, two hours: it is {Medium}",
            Small when measures => $"its size says {Small} and names what must be measured first: it is {Medium}",
            Small when files.Count == 0 => $"its size says {Small} and names no file its solution touches, its tests among them",
            Small when files.Select(file => (File: file, Wrong: NoFile(file, directories))).FirstOrDefault(each => each.Wrong is not null) is { File: { } named, Wrong: { } wrong } => $"its size says {Small} and names '{named}', which {wrong}: each entry is one file, by its path from the root alone",
            Small or Medium or Big => null,
            var other => $"its size is judged '{other}', which is none of {string.Join(", ", All)}",
        };

    /// <summary>Why <paramref name="path"/> is no one file's path, by the rule of a work item's owned path and beyond it; null where it is.</summary>
    private static string? NoFile(string path, Func<string, bool> directories)
        => GlobPattern.Problem(path) is { } problem ? problem
            : path.AsSpan().ContainsAny('*', '?') ? "is a pattern"
            : path.EndsWith('/') || directories(path) ? "is a directory"
            : Path.GetExtension(path).Any(char.IsWhiteSpace) ? "says more than a path"
            : null;
}
