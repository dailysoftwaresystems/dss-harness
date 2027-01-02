using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Json;
using DssHarness.Core.Text;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The text an audit of a plan is given of the plan's work items (<see cref="WorkflowExpressions.RunToAudit"/>), and its one
/// owner: the items whole where no audit of them ended before, and else what the last one that did found, and what the plan
/// changed since that audit read it - so a later audit reads what changed, and never the plan again from its start, which
/// the last one read of the same code.
/// </summary>
internal static class PlanToAudit
{
    /// <summary>The items whole, as a first audit reads them.</summary>
    /// <param name="items">The items, as their plan check passed them.</param>
    public static string Whole(JsonArray items) => $"No audit read them before. The items, whole:\n\n{items.ToText(AgentEnvelope.Written)}";

    /// <summary>
    /// What the last audit found, and what each item changed since: a member that changed by the lines it lost and gained, an
    /// item put in whole, one taken out or left as it was by its name - and how the plan whole is read. Linear in the two
    /// plans, but for the comparing of a text's own lines.
    /// </summary>
    /// <param name="audit">The last audit's spelling.</param>
    /// <param name="findings">Its findings.</param>
    /// <param name="before">The items it read.</param>
    /// <param name="now">The items as they now are.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="check">The spelling of the check that passed the items as they now are, whose output holds them.</param>
    public static string Changed(string audit, IReadOnlyList<string> findings, JsonArray before, JsonArray now, string run, string check)
    {
        ArgumentNullException.ThrowIfNull(findings);

        var said = new StringBuilder();
        var was = ByName(before);
        var items = ByName(now);

        said.Append(CultureInfo.InvariantCulture, $"'{audit}' read them before, and found:\n\n");
        said.Append(findings.Count == 0 ? "nothing\n" : string.Concat(Work.Each(findings).Select(finding => $"- {finding}\n")));
        said.Append("\nWhat changed since it read them, all of it; what is not named here stands word for word as it read it. A line that begins with - was there then, one that begins with + is there now.\n");

        foreach (var (name, item) in Work.Each(items))
        {
            said.Append(CultureInfo.InvariantCulture, $"\nItem '{name}'");

            if (!was.TryGetValue(name, out var old))
            {
                said.Append(CultureInfo.InvariantCulture, $" is new, whole: {item.ToText(AgentEnvelope.Written)}\n");
            }
            else if (JsonWalk.Same(old, item))
            {
                said.Append(" is as it was.\n");
            }
            else
            {
                said.Append(":\n");
                Members(said, old, item);
            }
        }

        foreach (var name in Work.Each(was.Keys).Where(name => !items.ContainsKey(name)))
        {
            said.Append(CultureInfo.InvariantCulture, $"\nItem '{name}' was taken out.\n");
        }

        said.Append(CultureInfo.InvariantCulture, $"\nThe items whole, should what changed bear on more of them: {AgentTools.HarnessRead} with {OrchestratorStateService.CommandName}, the run '{run}', the step '{check}' and its output raw.");
        return said.ToString();
    }

    /// <summary>What each member of an item lost and gained, each by its place in the item, in the order the item now holds them.</summary>
    private static void Members(StringBuilder said, JsonObject before, JsonObject now)
    {
        var was = Texts(before);
        var items = Texts(now);

        foreach (var place in Work.Each(items.Keys.Concat(was.Keys.Where(place => !items.ContainsKey(place)))))
        {
            var older = was.GetValueOrDefault(place) ?? [];
            var newer = items.GetValueOrDefault(place) ?? [];

            if (older.SequenceEqual(newer, StringComparer.Ordinal))
            {
                continue;
            }

            said.Append("  ").Append(place).Append(":\n");

            foreach (var run in SequenceDiff.Of(older, newer, StringComparer.Ordinal).Where(run => !run.Equal))
            {
                Lines('-', older, run.Before, run.BeforeCount);
                Lines('+', newer, run.After, run.AfterCount);
            }
        }

        void Lines(char mark, List<string> lines, int from, int count)
        {
            foreach (var line in Work.Each(lines.Skip(from).Take(count)))
            {
                said.Append("  ").Append(mark).Append(' ').Append(line).Append('\n');
            }
        }
    }

    /// <summary>
    /// Every text <paramref name="item"/> holds, by its place: a member by its name, an object of a list by what names it, and
    /// the lines of a text, or the values of a list of them, together under their one place. A loop, never a call of itself:
    /// a plan nests as deep as it was answered.
    /// </summary>
    private static Dictionary<string, List<string>> Texts(JsonObject item)
    {
        var texts = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var left = new Stack<(string Place, JsonNode? Node)>();
        left.Push((string.Empty, item));

        while (left.TryPop(out var at))
        {
            Work.Step();

            switch (at.Node)
            {
                case JsonObject members:
                    foreach (var (name, member) in members.Reverse())
                    {
                        left.Push((at.Place.Length == 0 ? name : $"{at.Place}.{name}", member));
                    }

                    break;

                case JsonArray list:
                    foreach (var each in list.Reverse())
                    {
                        left.Push((each is JsonObject named ? $"{at.Place} '{NameOf(named)}'" : at.Place, each));
                    }

                    break;

                default:
                    if (!texts.TryGetValue(at.Place, out var lines))
                    {
                        texts.Add(at.Place, lines = []);
                    }

                    lines.AddRange(at.Node is JsonValue value && value.TryGetValue<string>(out var text) ? text.ReplaceLineEndings("\n").Split('\n') : [at.Node?.ToText(AgentEnvelope.Written) ?? "null"]);
                    break;
            }
        }

        return texts;
    }

    /// <summary>What names an object of a list: its id, its name, its class or its path, else its first member's text.</summary>
    private static string NameOf(JsonObject named)
        => (named["id"] ?? named["name"] ?? named["class"] ?? named["path"] ?? named.FirstOrDefault().Value) is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    /// <summary>The items by their names, in their order; the plan's check holds each name to one item.</summary>
    private static Dictionary<string, JsonObject> ByName(JsonArray items)
    {
        var named = new Dictionary<string, JsonObject>(StringComparer.Ordinal);

        foreach (var item in Work.Each(items.OfType<JsonObject>()))
        {
            named[NameOf(item)] = item;
        }

        return named;
    }
}
