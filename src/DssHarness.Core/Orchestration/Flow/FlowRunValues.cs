using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's own values as one reading of them is handed them - each <c>run.&lt;name&gt;</c> made on its first read by
/// the run's one maker of it, and kept for that reading's later reads - one template's fill, one expression's evaluation,
/// one advisor's question: a prompt that never names <c>run.ran</c> never has every check the run ran spelt for it, and
/// one that does pays that value's size once, however often it names it. The one reading of a path rooted at <c>run</c>
/// (<see cref="Read"/>, <see cref="ReadBy"/>), which the engine's templates and the advisor's prompt both read by: by name
/// alone, as the check reads it (<see cref="Own"/>).
/// </summary>
public sealed class FlowRunValues
{
    /// <summary>The root every value here is read under.</summary>
    internal const string Root = "run";

    /// <summary>Makes one value by its name.</summary>
    private readonly Func<string, JsonNode?> _make;

    /// <summary>The path what the loops left is read by.</summary>
    internal static readonly FlowExpression.Path LeftoverPath = (FlowExpression.Path)FlowExpression.Parse($"{Root}.{WorkflowExpressions.RunLeftover}");

    /// <summary>Gives what each loop of the run left, with where each came from; null where none says it.</summary>
    private readonly Func<(JsonObject Left, IReadOnlyDictionary<string, FlowOrigin>? From)>? _left;

    /// <summary>What the loops left, once it was read.</summary>
    private FlowExpression.PathRead? _leftRead;

    /// <summary>Every value made so far, by its name: null where its maker made none.</summary>
    private readonly Dictionary<string, JsonNode?> _made = new(StringComparer.Ordinal);

    /// <summary>The names made, in the order they were first read.</summary>
    private readonly List<string> _order = [];

    /// <summary>Values made by <paramref name="make"/>, each on its first read.</summary>
    /// <param name="make">Makes one value by its name, of the run as it stands; null where it holds none of that name.</param>
    /// <param name="left">What each loop of the run left, by the loop's name, with where each came from; null where none says it.</param>
    internal FlowRunValues(Func<string, JsonNode?> make, Func<(JsonObject Left, IReadOnlyDictionary<string, FlowOrigin>? From)>? left = null)
    {
        ArgumentNullException.ThrowIfNull(make);

        _make = make;
        _left = left;
    }

    /// <summary>The one text of what the run's loops left: each loop, and what it left, joined by a semicolon; none where no loop left anything.</summary>
    /// <param name="left">What each left, by the loop's name, in the order they ended.</param>
    internal static string LeftSaid(JsonObject left)
        => left.Count == 0 ? FlowChecks.None : string.Join("; ", left.Select(loop => $"'{loop.Key}' left {FlowValue.Of(loop.Value?.Copy()).AsTemplateText()}"));

    /// <summary>
    /// What the run's own are, as a refusal of a read that names none says it - the check's (<c>WorkflowValidator</c>) and a
    /// fill's of a prompt changed after it (<see cref="ReadBy"/>): the values an expression reads, then the texts a template
    /// reads too, in the order the workflow's reader knows them.
    /// </summary>
    internal static string Own
        => $"an expression reads {string.Join(", ", WorkflowExpressions.RunValues.Keys.Select(name => $"{Root}.{name}"))}, and a template {string.Join(", ", WorkflowExpressions.RunTexts.Select(name => $"{Root}.{name}"))} too";

    /// <summary>One value by its name: made on its first read and kept, so a second read of it costs nothing more.</summary>
    /// <param name="name">The value's name, as <c>run.&lt;name&gt;</c> reads it.</param>
    /// <returns>The value; null for a name the run holds none of.</returns>
    public JsonNode? Of(string name)
    {
        if (_made.TryGetValue(name, out var made))
        {
            return made;
        }

        made = _make(name);
        _made[name] = made;
        _order.Add(name);

        return made;
    }

    /// <summary>
    /// A path rooted at <c>run</c>, as a template or an expression reads it (<see cref="ReadBy"/>). What the loops left is
    /// read with what each left, and where that came from, for a reading that keeps what it read.
    /// </summary>
    /// <param name="path">The path, its root <c>run</c>.</param>
    /// <exception cref="UnresolvedReadException">The path names none of the run's own.</exception>
    public FlowExpression.PathRead Read(FlowExpression.Path path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (_left is null || !IsLeftover(path))
        {
            return ReadBy(path, Of);
        }

        if (_leftRead is null)
        {
            var (left, from) = _left();
            _leftRead = new(FlowValue.Of(LeftSaid(left)), 1) { From = from, Left = left };
        }

        return _leftRead.Value;
    }

    /// <summary>Whether <paramref name="path"/>, rooted at <c>run</c>, reads what the loops left.</summary>
    internal static bool IsLeftover(FlowExpression.Path path) => path.Steps is [{ Key: WorkflowExpressions.RunLeftover }, ..];

    /// <summary>
    /// The one reading of a path rooted at <c>run</c> by the values <paramref name="of"/> gives by name: <c>run.&lt;name&gt;</c>
    /// reads that value alone, walking the path's first key - read so of the values made as they are read and of those kept
    /// where an advisor's question was raised (<see cref="FlowRunValuesKept"/>) alike. The run's own are read by name alone,
    /// as the check holds every template and expression to: a path that names none - <c>run</c> with nothing after it, read
    /// in a prompt file changed after the check - is refused where it is read, saying what the run's own are, as the check
    /// refuses it (<see cref="FlowRefusedReads"/>, which the engine's and the advisor's fills ask before they read anything of
    /// a placeholder).
    /// </summary>
    /// <param name="path">The path, its root <c>run</c>.</param>
    /// <param name="of">One value by its name.</param>
    /// <exception cref="UnresolvedReadException">The path names none of the run's own.</exception>
    internal static FlowExpression.PathRead ReadBy(FlowExpression.Path path, Func<string, JsonNode?> of)
    {
        ArgumentNullException.ThrowIfNull(path);
        FlowRefusedReads.Refuse(path);

        return new(of(path.Steps[0].Key!) is { } one ? FlowValue.Of(one) : FlowValue.Missing, 1);
    }

    /// <summary>
    /// The advisor's prompt <paramref name="template"/>, read where its question was raised, with the values it reads made
    /// now - each <c>run.&lt;name&gt;</c> it reads once, on whichever side of an operator of a placeholder, each placeholder
    /// read as its fill parses it (<see cref="WorkflowExpressions.FilledReads"/>); a read that names none makes nothing, for its
    /// fill refuses it before it reads anything of that placeholder (<see cref="FlowRefusedReads"/>) - and kept so
    /// (<see cref="FlowRunValuesKept"/>): what is handed over makes nothing after, so it is read as the run stood where it
    /// was made, from any thread, and holds no value the prompt does not read. The one maker of an advisor's prompt, so
    /// the prompt and the values it reads are never apart.
    /// </summary>
    /// <param name="template">The prompt as read; null where the run reads no workflow files, which reads none.</param>
    internal FlowAdvisorPrompt KeptFor(string? template)
    {
        foreach (var read in template is null ? [] : WorkflowExpressions.FilledReads(template))
        {
            if (!string.Equals(read.Root, Root, StringComparison.Ordinal) || read.Names is not [_, var name, ..])
            {
                continue;
            }

            _ = Of(name);

            // With what each loop left, and where that came from, beside the one text of it.
            if (name == WorkflowExpressions.RunLeftover)
            {
                _ = Read(LeftoverPath);
            }
        }

        return new(template, new FlowRunValuesKept(new Dictionary<string, JsonNode?>(_made, StringComparer.Ordinal), [.. _order], _leftRead));
    }
}

/// <summary>
/// The run's own values one advisor's prompt reads, made where its question was raised and kept so
/// (<see cref="FlowRunValues.KeptFor"/>): read-only, making nothing after, so the advisor reads the run as the asking left
/// it from any thread. A read of a value the prompt read there does not read is refused, never made.
/// </summary>
public sealed class FlowRunValuesKept
{
    /// <summary>Every value made where the question was raised, by its name: null where its maker made none.</summary>
    private readonly Dictionary<string, JsonNode?> _made;

    /// <summary>Holds <paramref name="made"/>, made in the order <paramref name="order"/> says.</summary>
    /// <param name="made">The values made, by name.</param>
    /// <param name="order">Their names, in the order they were first read.</param>
    /// <param name="left">What the loops left, as it was read; null where the prompt does not read it.</param>
    internal FlowRunValuesKept(Dictionary<string, JsonNode?> made, IReadOnlyList<string> order, FlowExpression.PathRead? left = null)
    {
        _made = made;
        Made = order;
        Left = left;
    }

    /// <summary>What the run's loops left as it was read, with what each left and where that came from; null where the prompt does not read it.</summary>
    internal FlowExpression.PathRead? Left { get; }

    /// <summary>Each value made, by its name, in the order it was first read - those the prompt reads, and no other.</summary>
    public IReadOnlyList<string> Made { get; }

    /// <summary>One value by its name, as it was made where the question was raised.</summary>
    /// <param name="name">The value's name, as <c>run.&lt;name&gt;</c> reads it.</param>
    /// <returns>The value; null for a name the run holds none of.</returns>
    /// <exception cref="UnresolvedReadException">The prompt read where the question was raised does not read this one.</exception>
    public JsonNode? Of(string name)
        => _made.TryGetValue(name, out var made)
            ? made
            : throw new UnresolvedReadException($"'{{{FlowRunValues.Root}.{name}}}' was not made where the question was raised: the prompt read there does not read it");

    /// <summary>A path rooted at <c>run</c>, read as every reading of the run's values reads one (<see cref="FlowRunValues.ReadBy"/>).</summary>
    /// <param name="path">The path, its root <c>run</c>.</param>
    /// <exception cref="UnresolvedReadException">The path names none of the run's own, or one the prompt read where the question was raised does not read.</exception>
    public FlowExpression.PathRead Read(FlowExpression.Path path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Left is { } left && FlowRunValues.IsLeftover(path) ? left : FlowRunValues.ReadBy(path, Of);
    }
}

/// <summary>
/// The advisor's prompt as the asking read it where its question was raised, and the run's own values it reads, made there
/// (<see cref="FlowRunValues.KeptFor"/>, its one maker): one value, so a prompt is never handed with values made for
/// another.
/// </summary>
public sealed class FlowAdvisorPrompt
{
    /// <summary>Holds the prompt and the values made for it.</summary>
    /// <param name="text">The prompt as read; null where the run reads no workflow files.</param>
    /// <param name="values">The run's values it reads, made where it was read.</param>
    internal FlowAdvisorPrompt(string? text, FlowRunValuesKept values)
    {
        Text = text;
        Values = values;
    }

    /// <summary>
    /// The advisor's prompt, read where the question was raised - in the directory of the workflow that declares the
    /// advisor - as the bar is: the text the advisor fills. Null where the run reads no workflow files - a run held in
    /// memory alone - and the advisor then refuses the asking, saying so.
    /// </summary>
    public string? Text { get; }

    /// <summary>The run's own values <see cref="Text"/> reads (<c>run.&lt;name&gt;</c>), made where it was read, each once, and no other.</summary>
    public FlowRunValuesKept Values { get; }
}
