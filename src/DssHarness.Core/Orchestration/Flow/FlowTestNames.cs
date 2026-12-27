using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Units a check named for one work item.</summary>
/// <param name="Item">The item, by its name.</param>
/// <param name="Named">The units, each once.</param>
public sealed record FlowItemNames(string Item, IReadOnlyList<AffectedNamed> Named);

/// <summary>
/// The one owner of how a check's answer names tests for the run's work items: the findings of a review, each of the item it reviews, and the answer of an audit, which
/// says the item (<c>namesTests</c>). Each test is one unit's or one test's name, exactly as a leg's runner lists it, never read as a pattern.
/// </summary>
public static class FlowTestNames
{
    /// <summary>The member that names the tests: of a finding, and, as a list of its own, of an audit's answer.</summary>
    public const string TestsMember = "tests";

    /// <summary>The member of each entry of an audit's list that names the work item.</summary>
    public const string ItemMember = "item";

    /// <summary>What is wrong with a list of tests that holds what no listing could.</summary>
    internal const string NoUnit = "holds what is no test unit: each is one unit's or one test's name, exactly as a leg's runner lists it";

    /// <summary>The tests <paramref name="findings"/> name, a review's, each once in the order named, whatever each finding's aspect.</summary>
    /// <param name="findings">The findings, which <see cref="FindingRoutes.Problems"/> finds nothing wrong with.</param>
    public static IReadOnlyList<AffectedNamed> OfReview(JsonArray findings)
    {
        ArgumentNullException.ThrowIfNull(findings);

        return Named(findings.OfType<JsonObject>().Select(finding => finding[TestsMember]), AffectedNamers.Review);
    }

    /// <summary>The tests <paramref name="output"/>, the answer of an audit, names, by the work item each is of, in the order first named.</summary>
    /// <param name="output">The answer, which <see cref="Problems"/> finds nothing wrong with.</param>
    /// <param name="by">Which audit it is (<see cref="AffectedNamers.Audits"/>).</param>
    public static IReadOnlyList<FlowItemNames> OfAudit(JsonNode? output, string by)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);

        return [.. (EntriesOf(output) ?? []).OfType<JsonObject>()
            .Where(entry => !string.IsNullOrWhiteSpace(TextOf(entry[ItemMember])))
            .GroupBy(entry => TextOf(entry[ItemMember])!, StringComparer.Ordinal)
            .Select(item => new FlowItemNames(item.Key, Named(item.Select(entry => entry[TestsMember]), by)))
            .Where(item => item.Named.Count > 0)];
    }

    /// <summary>Why what <paramref name="output"/>, an audit's answer, names cannot be taken, each problem a path in it and what is wrong there; empty where all of it can.</summary>
    /// <param name="output">The answer.</param>
    /// <param name="items">The names of the work items it may name.</param>
    public static IReadOnlyList<string> Problems(JsonNode? output, IReadOnlySet<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (EntriesOf(output) is not { } entries)
        {
            return [$"{TestsMember}: is no list of the tests named for a work item"];
        }

        var problems = new List<string>();

        for (var at = 0; at < entries.Count; at++)
        {
            var place = $"{TestsMember}[{at.ToString(CultureInfo.InvariantCulture)}]";
            var entry = entries[at] as JsonObject;
            var item = TextOf(entry?[ItemMember]);

            if (item is null || !items.Contains(item))
            {
                problems.Add($"{place}.{ItemMember}: '{item ?? "none"}' is no work item of the run: "
                    + (items.Count == 0 ? "it has none" : $"name one exactly, of {string.Join(", ", items.Order(StringComparer.Ordinal).Select(name => $"'{name}'"))}"));
            }

            if (entry?[TestsMember] is not { } tests || !AreUnits(tests))
            {
                problems.Add($"{place}.{TestsMember}: {NoUnit}");
            }
        }

        return problems;
    }

    /// <summary>Whether <paramref name="tests"/> is a list of units: each a text that says something.</summary>
    internal static bool AreUnits(JsonNode tests) => tests is JsonArray units && units.All(unit => !string.IsNullOrWhiteSpace(TextOf(unit)));

    /// <summary>How a reader is told who named a unit, of <see cref="AffectedNamers.Checks"/>.</summary>
    /// <param name="by">Who named it.</param>
    internal static string Said(string by) => by switch
    {
        AffectedNamers.Review => "a review named it",
        AffectedNamers.SelfAudit => "the self-audit named it",
        _ => "the audit of its plan named it, before anything of it was built",
    };

    private static JsonArray? EntriesOf(JsonNode? output) => (output as JsonObject)?[TestsMember] as JsonArray;

    private static IReadOnlyList<AffectedNamed> Named(IEnumerable<JsonNode?> lists, string by)
        => AffectedNamed.Each(lists.SelectMany(list => list as JsonArray ?? []).Select(TextOf).Where(unit => !string.IsNullOrWhiteSpace(unit)).Select(unit => new AffectedNamed(unit!, by)));

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
