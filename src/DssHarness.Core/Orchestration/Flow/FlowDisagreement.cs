using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A person's disagreement with how one work item is being done, as the plan update that takes it holds it
/// (<see cref="FlowUpdateEntry.Disagreement"/>): the item, what the planning step judged of their way, and the question it
/// came to or came from.
/// </summary>
/// <param name="Item">The work item, by its name.</param>
/// <param name="Instance">The item's instance, by its whole spelling, which tells it from another of its name; null for one planned and not begun.</param>
/// <param name="Question">The question it was put to the person in, or - with <paramref name="Idea"/> or <paramref name="Against"/> - the one it was given to; null before one is asked.</param>
/// <param name="Idea">The place, from 1, of the idea typed to <paramref name="Question"/> this update weighs; null for any other.</param>
/// <param name="Against">What the person was told against their way before they decided for it all the same (<see cref="TurnedDownSaid"/>); null where they did not.</param>
/// <param name="Verdict">What the planning step judged, one of <see cref="Verdicts"/>; null until it did.</param>
/// <param name="Why">Why, in its words.</param>
/// <param name="Shown">The places in the code or the run's records that show it.</param>
/// <param name="KeepDays">What finishing the item its present way takes, in a person's working days.</param>
/// <param name="MineDays">What the person's way takes, in the same.</param>
public sealed record FlowDisagreement(
    string Item,
    string? Instance = null,
    string? Question = null,
    int? Idea = null,
    string? Against = null,
    string? Verdict = null,
    string? Why = null,
    IReadOnlyList<string>? Shown = null,
    decimal? KeepDays = null,
    decimal? MineDays = null)
{
    /// <summary>The person's way holds: the plan is updated with it.</summary>
    public const string Holds = "holds";

    /// <summary>Something in the code or the run's records contradicts it.</summary>
    public const string DoesNotHold = "doesNotHold";

    /// <summary>It cannot be told what is meant, or whether it holds.</summary>
    public const string Unclear = "unclear";

    /// <summary>Every verdict, as the planning step answers one.</summary>
    public static readonly IReadOnlyList<string> Verdicts = [Holds, DoesNotHold, Unclear];

    /// <summary>What the planning step's judgement is made of, by the members of its answer.</summary>
    public static readonly IReadOnlyList<string> Members = ["verdict", "why", "shown", "keepDays", "mineDays"];

    /// <summary>Whether this is the disagreement as it was first given, which asks the person where it does not hold - never one given to that question.</summary>
    [JsonIgnore]
    public bool IsFirst => Idea is null && Against is null;

    /// <summary>Whether it was judged, and not to hold.</summary>
    [JsonIgnore]
    public bool IsTurnedDown => Verdict is DoesNotHold or Unclear;

    /// <summary>The disagreement as it stands before its planning step judges it.</summary>
    public FlowDisagreement Unjudged() => this with { Verdict = null, Why = null, Shown = null, KeepDays = null, MineDays = null };

    /// <summary>What is wrong with it, said of it as its subject; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Item) ? "its disagreement names no work item"
            : Question is not null && !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : Idea is < 1 || Idea is not null && Question is null ? "its idea is none of a question's"
            : Against is not null && (Question is null || string.IsNullOrWhiteSpace(Against)) ? "it was decided for all the same, and says not what was said against it or in which question"
            : Verdict is not null && !Verdicts.Contains(Verdict, StringComparer.Ordinal) ? $"'{Verdict}' is no verdict of a disagreement"
            : IsTurnedDown && string.IsNullOrWhiteSpace(Why) ? "it says not why the person's way was turned down"
            : FlowDays.Problem(KeepDays) ?? FlowDays.Problem(MineDays);

    /// <summary>This disagreement as <paramref name="answer"/>, the member of the planning step's answer that judges it, says; null with what is wrong where it does not read.</summary>
    /// <param name="answer">The member.</param>
    /// <param name="decided">Whether the person's way is decided - they decided for it all the same, or their idea was taken as their answer - so it is carried out and never turned down.</param>
    /// <param name="problem">What is wrong with it, said of it as its subject; null where nothing is.</param>
    public FlowDisagreement? JudgedBy(JsonNode? answer, bool decided, out string? problem)
    {
        if (answer is not JsonObject said)
        {
            problem = $"is empty, and the person disagrees with how '{Item}' is being done: say first whether their way holds";
            return null;
        }

        var judged = this with
        {
            Verdict = TextOf(said["verdict"]),
            Why = TextOf(said["why"]),
            Shown = [.. (said["shown"] as JsonArray ?? []).Select(TextOf).OfType<string>().Where(place => !string.IsNullOrWhiteSpace(place))],
            KeepDays = DaysOf(said["keepDays"]),
            MineDays = DaysOf(said["mineDays"]),
        };

        problem = judged.Verdict is null || !Verdicts.Contains(judged.Verdict, StringComparer.Ordinal) ? $"has the verdict '{judged.Verdict}': it is one of {string.Join(", ", Verdicts)}"
            : judged.Why?.Any(char.IsLetterOrDigit) is not true ? "says no why"
            : judged.Verdict == DoesNotHold && judged.Shown.Count == 0 ? "says the person's way does not hold and shows it by no place: name each in shown, a file with its line or a record of the run"
            : judged.IsTurnedDown && decided ? "turns down a way the person decided for: carry it out as they ask, with the verdict holds and what speaks against it in why"
            : judged.KeepDays is null || judged.MineDays is null ? "says not what each way takes: keepDays and mineDays, in a person's working days, each more than none"
            : (FlowDays.Problem(judged.KeepDays) ?? FlowDays.Problem(judged.MineDays)) is { } days ? $"does not stand: {days}"
            : null;

        return problem is null ? judged : null;
    }

    /// <summary>Why it was turned down, and by which place, as the question, the update's entry and the report say it.</summary>
    public string TurnedDownSaid()
        => $"{(Verdict == Unclear ? "Whether your way holds is not clear" : "Your way does not hold")}: {ReportText.Sentence(Why ?? string.Empty)}{(Shown is { Count: > 0 } shown ? $" Shown by {string.Join(", ", shown)}." : string.Empty)}";

    /// <summary>What the report says of it beside its update: the work item, whose word it is, and what was judged or said against it.</summary>
    public string Said()
        => $"on work item '{Item}'"
            + (Question is null ? string.Empty : Against is not null ? $", your way all the same, answered to '{Question}'" : Idea is { } place ? $", idea {place.ToString(System.Globalization.CultureInfo.InvariantCulture)} given to '{Question}'" : $", asked of you in '{Question}'")
            + (Verdict is null ? ": not judged" : Verdict == Holds ? $": it holds: {ReportText.Sentence(Why ?? string.Empty)}" : $": {TurnedDownSaid()}")
            + (Against is { } against ? $"{(Verdict is null ? "." : string.Empty)} Against it: {against}" : string.Empty);

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static decimal? DaysOf(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.Number && decimal.TryParse(value.ToText(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var days)
            ? days
            : null;
}
