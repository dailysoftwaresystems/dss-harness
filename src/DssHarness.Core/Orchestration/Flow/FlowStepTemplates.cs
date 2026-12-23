using System.Diagnostics;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Fills one template of a step, by the one grammar and the names the step reads; <see langword="null"/>, saying why in
/// <paramref name="problem"/>, where a name it reads gives nothing.
/// </summary>
/// <param name="template">The template, as the definition writes it.</param>
/// <param name="problem">Why it could not be filled; null where it was.</param>
public delegate string? FlowTemplateFiller(string template, out string? problem);

/// <summary>
/// The template keys of a step - the text it hands on, which its type's table marks
/// (<see cref="WorkflowStepTypes.StepType.TemplateKeys"/>) - read and filled in one place: the definition's check reads
/// each text, and the engine fills each where the step starts, so the two never take different texts for one key.
/// </summary>
/// <remarks>
/// A scalar key is one text, a list key one text for each member, a map key one for each value. A pause's
/// <c>question</c> is filled as the pause asks, not where a step starts, and is left as written here.
/// </remarks>
public static class FlowStepTemplates
{
    /// <summary>The texts of the template key <paramref name="key"/> of <paramref name="step"/>, each as written.</summary>
    /// <param name="step">The step.</param>
    /// <param name="key">A key its type marks a template.</param>
    /// <exception cref="UnreachableException">The key is no template key any type marks.</exception>
    public static IReadOnlyList<string> Texts(WorkflowStep step, string key)
    {
        ArgumentNullException.ThrowIfNull(step);

        return key switch
        {
            "filterFrom" => step.FilterFrom is null ? [] : [step.FilterFrom],
            "affected" => step.Affected is null ? [] : [step.Affected],
            "noTests" => step.NoTests is null ? [] : [step.NoTests],
            "exclude" => step.Exclude,
            "labels" => step.Labels,
            "inputs" => [.. step.Inputs.Values],
            "base" => step.Base is null ? [] : [step.Base],
            "branch" => step.Branch is null ? [] : [step.Branch],
            "commit" => step.Commit is null ? [] : [step.Commit],
            "message" => step.Message is null ? [] : [step.Message],
            "variables" => [.. step.Variables.Values],
            "title" => step.Title is null ? [] : [step.Title],
            "question" => step.Question is null ? [] : [step.Question],
            _ => throw new UnreachableException($"'{key}' is marked a template key of '{step.Type}', and nothing reads it."),
        };
    }

    /// <summary>
    /// <paramref name="step"/> with every template key of its type filled by <paramref name="fill"/>, but a pause's
    /// <c>question</c>. A member of a test's <c>exclude</c> or <c>labels</c> that fills to an empty text is not given;
    /// its <c>filter</c> is a list the engine reads where the step starts, never a
    /// template. <see langword="null"/> where one cannot be filled, naming the key in <paramref name="key"/> and why in
    /// <paramref name="problem"/>.
    /// </summary>
    /// <param name="step">The step, as it starts.</param>
    /// <param name="fill">Fills one text.</param>
    /// <param name="key">The key that could not be filled; null where every one was.</param>
    /// <param name="problem">Why; null where every one was filled.</param>
    public static WorkflowStep? Fill(WorkflowStep step, FlowTemplateFiller fill, out string? key, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(fill);

        key = null;
        problem = null;

        var filled = step;

        foreach (var templateKey in (step.Type is null ? null : WorkflowStepTypes.Find(step.Type))?.TemplateKeys ?? [])
        {
            if (templateKey == "question")
            {
                continue;
            }

            var texts = new List<string>();

            foreach (var text in Texts(step, templateKey))
            {
                if (fill(text, out var unreadable) is not { } value)
                {
                    key = templateKey;
                    problem = unreadable;
                    return null;
                }

                texts.Add(value);
            }

            filled = templateKey switch
            {
                "filterFrom" => filled with { FilterFrom = texts.SingleOrDefault() },
                "affected" => filled with { Affected = texts.SingleOrDefault() },
                "noTests" => filled with { NoTests = texts.SingleOrDefault() },
                "exclude" => filled with { Exclude = [.. texts.Where(text => text.Length > 0)] },
                "labels" => filled with { Labels = [.. texts.Where(text => text.Length > 0)] },
                "inputs" => filled with { Inputs = Mapped(step.Inputs, texts) },
                "base" => filled with { Base = texts.SingleOrDefault() },
                "branch" => filled with { Branch = texts.SingleOrDefault() },
                "commit" => filled with { Commit = texts.SingleOrDefault() },
                "message" => filled with { Message = texts.SingleOrDefault() },
                "variables" => filled with { Variables = Mapped(step.Variables, texts) },
                "title" => filled with { Title = texts.SingleOrDefault() },
                _ => throw new UnreachableException($"'{templateKey}' is marked a template key of '{step.Type}', and nothing fills it."),
            };
        }

        return filled;
    }

    /// <summary>A map's keys, each with its value filled, in the order the map gives them.</summary>
    private static Dictionary<string, string> Mapped(IReadOnlyDictionary<string, string> map, List<string> filled)
    {
        var mapped = new Dictionary<string, string>(map.Count, StringComparer.Ordinal);
        var at = 0;

        foreach (var name in map.Keys)
        {
            mapped[name] = filled[at++];
        }

        return mapped;
    }

    /// <summary>
    /// The classes of the work item <paramref name="template"/>, a reason step's prompt, shows - <c>{item.classes}</c>, or
    /// <c>{input.item.classes}</c> as the item pipeline's prompts spell it - read by <paramref name="read"/>, the very
    /// reader the template's fill reads its names by: so the classes handed to the step's runner under <c>classes</c>, for
    /// its pack to be seeded from (<see cref="FlowStepGraph"/>), are the ones the prompt shows, each once, whatever a use binds its
    /// <c>item</c> to - a forEach item's member, a step's output outside every forEach. Each placeholder is read as the fill
    /// reads it, and told by what it yields, never by what it reads: every one whose value a path of the classes gave
    /// (<see cref="FlowExpression.SourceOf"/>) - the path itself, the side a <c>??</c> takes, the members a <c>union</c> joins
    /// from one - hands it, in the order the prompt shows them, so <c>{item.classes ?? input.item.classes}</c> hands what the side the fill takes holds, and a read
    /// of one class (<c>{input.item.classes[0]}</c>) that class alone. One that only tests them
    /// (<c>{!empty(input.item.classes)}</c>), takes another value than theirs, or shows no class, hands none.
    /// Null for a template none of whose placeholders shows a class.
    /// </summary>
    /// <param name="template">The prompt's text, as written before it is filled.</param>
    /// <param name="read">Reads one path of a name, as the template's fill reads it, in the scope the step runs in.</param>
    public static JsonArray? ClassesOf(string template, Func<FlowExpression.Path, FlowExpression.PathRead> read)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(read);

        var shown = new List<JsonNode>();

        foreach (var name in WorkflowExpressions.PlaceholderNames(template))
        {
            try
            {
                var expression = FlowExpression.Parse(name);

                // One that names the classes nowhere yields none of them, and is left to the fill to read.
                if (expression.Paths().Any(ReadsClasses))
                {
                    shown.AddRange(Classes(expression.Evaluate(read, out var source), source));
                }
            }
            catch (Exception ex) when (ex is UnresolvedReadException or ArgumentException)
            {
                // What the fill refuses, it refuses itself and fails the step with why: no classes are read from it here.
            }
        }

        // A class two placeholders show is one class: each once, where it was first shown.
        return shown.Distinct(JsonWalk.BySaid).Select(one => one?.DeepClone()).ToArray() is { Length: > 0 } classes ? new JsonArray(classes) : null;
    }

    /// <summary>Whether <paramref name="path"/> reads the classes of a work item, whole or one of them.</summary>
    private static bool ReadsClasses(FlowExpression.Path path)
        => (string[])[path.Root, .. path.Steps.Where(step => step.IsKey).Select(step => step.Key!)] is ["input", "item", "classes"] or ["item", "classes"];

    /// <summary>
    /// The classes <paramref name="value"/> holds, by where it was read: what a path of the classes gave, or the members a
    /// joined list holds that one gave; none where it holds none of them.
    /// </summary>
    /// <param name="value">What a placeholder yields.</param>
    /// <param name="source">Where that was read; null where no path gave it as it is.</param>
    private static IEnumerable<JsonNode> Classes(FlowValue value, FlowExpression.Source? source)
    {
        IEnumerable<JsonNode?> declared = (value.ToNode(), source) switch
        {
            (JsonArray joined, { Members: { } members }) => joined.Where((_, at) => ReadsClasses(members[at].Path)),
            (JsonArray list, { Path: { } path }) when ReadsClasses(path) => list,
            (JsonObject one, { Path: { } path }) when ReadsClasses(path) => [one],
            _ => [],
        };

        return declared.OfType<JsonNode>();
    }
}
