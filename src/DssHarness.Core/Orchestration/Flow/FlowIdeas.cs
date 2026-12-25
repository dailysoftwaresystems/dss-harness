using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A person's working days, as an answer that makes work is estimated in: the one owner of what an estimate may be and how it is said.</summary>
public static class FlowDays
{
    /// <summary>What is wrong with <paramref name="days"/> as an estimate, said of it as its subject; null where nothing is.</summary>
    /// <param name="days">The estimate; null where none is given.</param>
    public static string? Problem(decimal? days)
        => days is { } given && given <= 0 ? $"its estimate is {Written(given)} days, and work takes more than none" : null;

    /// <summary>The estimate in words, <c>2 days of a person's work</c>.</summary>
    /// <param name="days">The estimate.</param>
    public static string Said(decimal days) => $"{Written(days)} day{(days == 1 ? string.Empty : "s")} of a person's work";

    private static string Written(decimal days) => days.ToString("0.############################", CultureInfo.InvariantCulture);
}

/// <summary>A quick win: a workaround and no solution, with what it takes and what it leaves unsolved.</summary>
/// <param name="Does">What it does: what is changed, and where.</param>
/// <param name="Days">What it takes, in a person's working days.</param>
/// <param name="Leaves">What it leaves unsolved.</param>
public record FlowQuickWin(string Does, decimal Days, string Leaves)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public virtual string? Problem()
        => string.IsNullOrWhiteSpace(Does) ? "its workaround says not what it does"
            : string.IsNullOrWhiteSpace(Leaves) ? "its workaround says not what it leaves unsolved"
            : FlowDays.Problem(Days) is { } days ? $"its workaround: {days}"
            : null;
}

/// <summary>
/// A quick win a recommendation gives beside the solution it recommends: a workaround, never a solution and never what is
/// recommended, offered as an answer of its own (<see cref="FlowQuestions.Workaround"/>).
/// </summary>
/// <param name="Answer">The answer of the question's that carries it out, which takes what it does as its text.</param>
/// <param name="Does">What it does: what is changed, and where.</param>
/// <param name="Days">What it takes, in a person's working days.</param>
/// <param name="Leaves">What it leaves unsolved.</param>
public sealed record FlowWorkaround(string Answer, string Does, decimal Days, string Leaves) : FlowQuickWin(Does, Days, Leaves)
{
    /// <inheritdoc/>
    public override string? Problem()
        => string.IsNullOrWhiteSpace(Answer) ? "its workaround names no answer that carries it out" : base.Problem();

    /// <summary>The workaround as whoever carries it out is told it: what to do, that a person chose it as a workaround, and what it leaves unsolved.</summary>
    public string Told() => $"{ReportText.Sentence(Does)} This is a workaround a person chose, not the solution. It leaves unsolved: {ReportText.Sentence(Leaves)}";
}

/// <summary>What one asking of the advisor for a question was charged to the run, as every document of the question says it; that it was charged stands with the spend itself (<see cref="FlowStepAdvice.Charged"/>).</summary>
/// <param name="Advice">The directory that holds the asking's records.</param>
/// <param name="Idea">The place among the question's ideas of the one it weighed, from 1; null for the asking of its recommendation.</param>
/// <param name="Usd">What it cost, as far as it could be counted; null where no turn was reported.</param>
/// <param name="Tokens">Every token it used; null where no turn was reported.</param>
/// <param name="Uncounted">Why its cost is not known past <paramref name="Usd"/>; null where it is.</param>
/// <param name="Agent">The agent whose tree it worked in, under which its records are; null where it worked in none.</param>
/// <param name="Model">The model that served it; null where its records do not say.</param>
public sealed record FlowAsking(string Advice, int? Idea = null, double? Usd = null, long? Tokens = null, string? Uncounted = null, string? Agent = null, string? Model = null);

/// <summary>
/// One idea a person typed to a question in their own words, and what was said of it. The advisor weighs it: one that holds
/// becomes the answer that carries it out, and the run goes on; one that does not, and one that is not clear, leaves the
/// question open as it stood, saying why.
/// </summary>
/// <param name="Words">The idea, in the person's words.</param>
/// <param name="At">When it was given.</param>
/// <param name="State">Where it stands, one of <see cref="States"/>.</param>
/// <param name="Through">How the person gave it: <c>answer-orchestrator</c> or <c>front-end</c>.</param>
/// <param name="Inbox">The id of the inbox entry it was handed over under; null where none was.</param>
/// <param name="Why">Why it stands so: why the answer carries it out, why it does not hold, or what is not clear; null while it waits.</param>
/// <param name="Shown">Where what it does not hold for is shown: places in the code or the run's records.</param>
/// <param name="Answer">The answer it became; null where it became none.</param>
/// <param name="Text">The text it became the answer with.</param>
/// <param name="Advice">The directory that holds how the advisor weighed it.</param>
/// <param name="Model">The model that weighed it.</param>
/// <param name="Changes">The answer it was typed to change, as the person saw it, where the question was answered already; null where it answers an open one.</param>
public sealed record FlowIdea(
    string Words,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string State = FlowIdea.Waiting,
    string? Through = null,
    string? Inbox = null,
    string? Why = null,
    IReadOnlyList<string>? Shown = null,
    string? Answer = null,
    string? Text = null,
    string? Advice = null,
    string? Model = null,
    string? Changes = null)
{
    /// <summary>It waits to be weighed, or is being weighed now.</summary>
    public const string Waiting = "waiting";

    /// <summary>It holds, and became the answer the run went on by.</summary>
    public const string Taken = "taken";

    /// <summary>Something the advisor read contradicts it.</summary>
    public const string DoesNotHold = "doesNotHold";

    /// <summary>It fits no answer, or could be two.</summary>
    public const string Unclear = "unclear";

    /// <summary>It could not be weighed, and says why.</summary>
    public const string NotWeighed = "notWeighed";

    /// <summary>It holds, and the run could not change the answer to what it became, and says why.</summary>
    public const string NotTaken = "notTaken";

    /// <summary>The question was answered, or withdrawn, before it was weighed.</summary>
    public const string Overtaken = "overtaken";

    /// <summary>The states an idea stands in.</summary>
    public static readonly IReadOnlyList<string> States = [Waiting, Taken, DoesNotHold, Unclear, NotWeighed, NotTaken, Overtaken];

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Words) ? "its words are empty"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state an idea stands in"
            : State is Taken && string.IsNullOrWhiteSpace(Answer) ? "it was taken, and says not as which answer"
            : State is DoesNotHold or Unclear or NotWeighed or NotTaken && string.IsNullOrWhiteSpace(Why) ? "it says not why it was not taken"
            : null;

    /// <summary>The idea as every document says it: the person's words, and what was said of it.</summary>
    public string Said()
        => $"your idea \"{Words}\"{(Changes is { } was ? $", to change the answer '{was}'," : string.Empty)} "
            + State switch
            {
                Taken => $"holds, and became '{Answer}'{(Text is { } text ? $" with \"{text}\"" : string.Empty)}{(Why is { } why ? $": {why}" : string.Empty)}",
                DoesNotHold => $"does not hold: {Why}{(Shown is { Count: > 0 } shown ? $" (shown by {string.Join(", ", shown)})" : string.Empty)}",
                Unclear => $"is not clear: {Why}",
                NotWeighed => $"could not be weighed: {Why}",
                NotTaken => $"holds, and did not change it: {Why}",
                Overtaken => "was not weighed: the question was settled first",
                _ when Changes is not null => "waits to be weighed, by the run's engine or, where none runs the run, by the next session: the answer then changes to the one that carries it out, or stands, saying why",
                _ => "waits to be weighed, by the run's engine or, where none runs the run, by the next session: the run then goes on by the answer that carries it out, or asks again saying why not",
            };
}

/// <summary>An idea the advisor is asked to weigh (<see cref="FlowAdvisorCall.Idea"/>).</summary>
/// <param name="Place">Its place among the question's ideas, from 1.</param>
/// <param name="Words">The idea, in the person's words.</param>
/// <param name="Before">Every idea typed to the question before it, each with what was said of it.</param>
/// <param name="Recommendation">The recommendation the question stands with.</param>
/// <param name="Changes">The answer it is to change, which the run goes on by meanwhile; null where it answers an open question.</param>
public sealed record FlowIdeaAsked(int Place, string Words, IReadOnlyList<FlowIdea> Before, FlowRecommendation Recommendation, string? Changes = null);

/// <summary>What the advisor says of an idea (<see cref="FlowAdvice.Idea"/>).</summary>
/// <param name="State"><see cref="FlowIdea.Taken"/>, <see cref="FlowIdea.DoesNotHold"/> or <see cref="FlowIdea.Unclear"/>.</param>
/// <param name="Shown">Where what it does not hold for is shown.</param>
public sealed record FlowIdeaWeighed(string State, IReadOnlyList<string> Shown);
