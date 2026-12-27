using System.Globalization;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>The notes a run's agents and a person sent the agents of its work items, as the report tells them.</content>
public static partial class FlowRunReport
{
    /// <summary>Each note, in the order sent, with who sent it to whom, what it says and what became of it.</summary>
    /// <param name="fates">What became of each (<see cref="FlowNoteFate.Of"/>).</param>
    /// <param name="ids">The run's instances.</param>
    private static JsonArray AgentNotesOf(IReadOnlyList<FlowNoteFate>? fates, FlowInstanceTree ids)
        => new([.. (fates ?? []).Select(fate => new JsonObject
        {
            ["id"] = fate.Note.Id,
            ["at"] = FlowTimeConverter.Written(fate.Note.At),
            ["from"] = fate.Note.From?.Name,
            ["to"] = fate.Note.To.Name,
            ["kind"] = fate.Note.Kind,
            ["path"] = fate.Note.Place?.Path,
            ["name"] = fate.Note.Place?.Name,
            ["text"] = fate.Note.Text,
            ["doubts"] = fate.Note.Doubts is { } doubts ? new JsonArray([.. doubts.Select(doubt => (JsonNode?)doubt)]) : null,
            ["state"] = fate.State,
            ["step"] = fate.Step is { } step ? ids.Spelt(step) : null,
            ["givenAt"] = fate.At is { } at ? FlowTimeConverter.Written(at) : null,
            ["said"] = fate.Line(ids),
        })]);

    /// <summary>
    /// The notes as lines: one for each two work items that sent each other notes, how many each way, so agents that go on
    /// answering one another are seen at once; then one for each note.
    /// </summary>
    /// <param name="notes">The notes, as <see cref="AgentNotesOf"/> gives them.</param>
    private static IEnumerable<string> LinesOfNotes(JsonArray notes)
    {
        var sent = notes.Where(note => note!["from"] is not null)
            .CountBy(note => (From: note!["from"]!.GetValue<string>(), To: note["to"]!.GetValue<string>()))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        foreach (var ((from, to), count) in sent.Where(pair => string.CompareOrdinal(pair.Key.From, pair.Key.To) < 0))
        {
            if (sent.TryGetValue((to, from), out var back))
            {
                yield return string.Create(CultureInfo.InvariantCulture, $"'{from}' and '{to}' sent each other notes: {count} one way and {back} the other");
            }
        }

        foreach (var note in notes)
        {
            yield return note!["said"]!.GetValue<string>();
        }
    }
}
