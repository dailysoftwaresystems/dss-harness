using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The older failures a work item's test step met that do not block it, one issue for each cause: its red tests proved red without the item's own changes too (<see cref="FlowProofVerdicts.Before"/>), which the
/// item does not name and no other work item of the run is found to need. One another item broke is that item's red; one that blocks the item (<see cref="FlowProofTest.Blocks"/>) is an issue of its own,
/// known by what failed, for its fix is held to that very test (<see cref="FlowOlderFailure"/>). The engine reports these as an agent reports an issue it met, so none is set aside unsaid.
/// </summary>
internal static class OlderReds
{
    /// <summary>
    /// The issues <paramref name="proof"/> shows, in the order their first test stands in it, none left out. Tests are of one issue where they fail with the same words (<see cref="Told"/>) at the same place of the
    /// tree, whichever leg ran them; one that says neither has an issue of its own. A cause met again, in this step or another, has the same <see cref="FlowPreExistingReport.Key"/>. Linear in the red tests and in what
    /// their failures say.
    /// </summary>
    /// <param name="proof">The step's proof; one that did not end, or is of no work item, shows none.</param>
    /// <param name="lines">The lines of the step's own run, which say how each test failed.</param>
    /// <param name="record">Where the proof is kept.</param>
    /// <returns>Each as it blocks nothing, naming its tests (<see cref="FlowPreExistingReport.Shown"/>); one the engine proved is marked so (<see cref="FlowPreExistingReport.MetIn"/>), where in the run's order being the run's to say.</returns>
    public static IReadOnlyList<FlowPreExistingReport> Of(FlowProof proof, IReadOnlyList<LedgerLine> lines, string record)
    {
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrWhiteSpace(record);

        if (proof is not { Ended: true, Item: not null })
        {
            return [];
        }

        var ran = lines.GroupBy(line => line.Leg, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var causes = new Dictionary<(string Title, string Where), Cause>();
        var inOrder = new List<Cause>();

        foreach (var leg in proof.Legs)
        {
            var line = ran.GetValueOrDefault(leg.Leg);
            var failures = leg.Whole is null ? LegFailures.ByName(line) : null;

            foreach (var test in leg.Tests.Where(IsOlder))
            {
                var failure = failures?.GetValueOrDefault(test.Test)?[0].Failure;
                var (title, where, said) = failure is not null ? OfFailure(test, failure)
                    : ($"{Named(leg, test)} is red, and its run says nothing of why", test.Unit ?? test.Test, null);

                if (!causes.TryGetValue((title, where), out var cause))
                {
                    causes[(title, where)] = cause = new Cause(title, where, said, test, leg);
                    inOrder.Add(cause);
                }

                cause.Tests.Add((leg, test));
            }
        }

        return [.. inOrder.Select(cause => cause.Report(proof.ItemSaid ?? "the work item", record))];
    }

    /// <summary>
    /// Says of each red test in <paramref name="output"/>, the step's, which cause it is of (<see cref="CauseMember"/>), null for none: so the records know every test of a cause, also of one whose issue stands
    /// already, of which nothing more is raised.
    /// </summary>
    /// <param name="output">The output, its proof told (<see cref="RedProof.Tell"/>).</param>
    /// <param name="issues">What <see cref="Of"/> gave of the same proof.</param>
    public static void Tell(JsonObject output, IReadOnlyList<FlowPreExistingReport> issues)
    {
        var causes = issues.SelectMany(issue => (issue.Shown ?? []).Select(red => (Red: (red.Leg, red.Test), Issue: issue))).ToDictionary(each => each.Red, each => each.Issue);

        foreach (var entry in (output["red"] as JsonArray ?? []).OfType<JsonObject>())
        {
            foreach (var test in (entry["tests"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var leg = entry["leg"]!.GetValue<string>();
                var name = test["test"]?.GetValue<string>();

                // A leg red as a whole is told by its own name.
                test[CauseMember] = causes.TryGetValue((leg, name == leg ? null : name), out var issue)
                    ? new JsonObject { ["title"] = issue.Title, ["where"] = issue.Where }
                    : null;
            }
        }
    }

    /// <summary>The member of a red test in a step's output that names the older problem it is of.</summary>
    public const string CauseMember = "cause";

    /// <summary>Whether <paramref name="test"/> is red without its item's changes, and no other work item of the run was found to need to be there for it.</summary>
    private static bool IsOlder(FlowProofTest test)
        => test is { Verdict: FlowProofVerdicts.Before, Blocks: false, Owner: null } && test.Candidates.All(candidate => candidate.Verdict != FlowProofCandidateVerdicts.Needed);

    /// <summary>Whether it is known that no other work item made <paramref name="test"/> red: which selected it is known, and it was red twice without the changes of each.</summary>
    private static bool IsProved(FlowProofTest test)
    {
        var without = test.Candidates.Where(candidate => candidate.Verdict == FlowProofCandidateVerdicts.NotNeeded).Select(candidate => candidate.Item).ToHashSet(StringComparer.Ordinal);

        return !test.SelectedUnknown && without.Count == test.Candidates.Count && test.Evidence.All(reach => without.Contains(reach.Item));
    }

    private static string Named(FlowProofLeg leg, FlowProofTest test) => leg.Whole is null ? $"test '{test.Test}'" : $"leg '{leg.Leg}'";

    /// <summary>What a test's failure is an issue of: its words and what it threw, in the function of the tree it failed in; where no frame of it is in the tree, in the test's class.</summary>
    private static (string Title, string Where, string? Said) OfFailure(FlowProofTest test, TestFailure failure)
    {
        var frame = failure.Frames.FirstOrDefault(each => each.InTree);
        var where = failure.File ?? failure.Class ?? test.Unit ?? test.Test;
        var title = Titled(failure.Message ?? failure.Exception?.Message, failure.Exception?.Type, frame?.Symbol);

        return (title ?? $"test '{test.Test}' {failure.Outcome}, and its run says nothing of why", where, failure.Message ?? failure.Exception?.Message);
    }

    /// <summary>
    /// The issue's title: the first line of what the failure says, as every run of it says it (<see cref="Told"/>), with what it threw and where. A message of more lines is told apart from another that begins as it does by a
    /// mark of the whole. Null where the failure says nothing.
    /// </summary>
    private static string? Titled(string? message, string? thrown, string? function)
    {
        var whole = message is null ? string.Empty : Told(message);
        var lines = whole.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length == 0 && thrown is null)
        {
            return null;
        }

        var said = lines.Length == 0 ? thrown! : thrown is null ? lines[0] : $"{thrown}: {lines[0]}";

        return $"{said}{(function is null ? string.Empty : $" - in {function}")}{(lines.Length > 1 ? $" [{FileContentHash.OfText(string.Join('\n', lines))[..8]}]" : string.Empty)}";
    }

    /// <summary>
    /// <paramref name="message"/> without what differs from one run of the same failure to the next: each path, number and long hexadecimal name, within quotes too, stands as a mark of its kind. What else is quoted stays: it is often the cause itself. One pass over it.
    /// </summary>
    /// <param name="message">What a failure says.</param>
    internal static string Told(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var told = new StringBuilder(message.Length);

        foreach (var line in message.ReplaceLineEndings("\n").Split('\n'))
        {
            if (told.Length > 0)
            {
                told.Append('\n');
            }

            var closes = Closing(line);

            for (var at = 0; at < line.Length;)
            {
                if (closes[at] > at)
                {
                    var quoted = line.AsSpan(at + 1, closes[at] - at - 1);
                    told.Append(line[at]);

                    if (quoted.ContainsAny('/', '\\'))
                    {
                        told.Append("<path>");
                    }
                    else
                    {
                        Words(told, quoted);
                    }

                    told.Append(line[at]);
                    at = closes[at] + 1;
                    continue;
                }

                var from = at++;

                while (at < line.Length && closes[at] <= at)
                {
                    at++;
                }

                Words(told, line.AsSpan(from, at - from));
            }
        }

        return told.ToString();
    }

    /// <summary>For each place of <paramref name="line"/> a quote opens at, the place the next one of its kind closes at; 0 for every other. Read once, from its end.</summary>
    private static int[] Closing(string line)
    {
        var closes = new int[line.Length];
        var next = new Dictionary<char, int>();

        for (var at = line.Length - 1; at >= 0; at--)
        {
            if (line[at] is not ('"' or '\'' or '`'))
            {
                continue;
            }

            // An apostrophe within a word, or a quote's end, opens nothing.
            if ((at == 0 || !char.IsLetterOrDigit(line[at - 1])) && next.TryGetValue(line[at], out var close))
            {
                closes[at] = close;
            }

            if (at == line.Length - 1 || !char.IsLetterOrDigit(line[at + 1]))
            {
                next[line[at]] = at;
            }
        }

        return closes;
    }

    /// <summary>Appends <paramref name="text"/>, each word of it as <see cref="Word"/> says it, the space between them as it is.</summary>
    private static void Words(StringBuilder told, ReadOnlySpan<char> text)
    {
        for (var at = 0; at < text.Length;)
        {
            if (char.IsWhiteSpace(text[at]))
            {
                told.Append(text[at++]);
                continue;
            }

            var from = at;

            while (at < text.Length && !char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            Word(told, text[from..at]);
        }
    }

    /// <summary>Appends <paramref name="word"/>: a path whole as one mark, else its letters with each number and each long hexadecimal name in it as one.</summary>
    private static void Word(StringBuilder told, ReadOnlySpan<char> word)
    {
        if (word.ContainsAny('/', '\\') && word.ContainsAnyExcept('/', '\\'))
        {
            told.Append("<path>");
            return;
        }

        for (var at = 0; at < word.Length;)
        {
            var from = at;
            var digits = false;

            while (at < word.Length && (char.IsAsciiHexDigit(word[at]) || (word[at] == '-' && at > from)))
            {
                digits |= char.IsAsciiDigit(word[at]);
                at++;
            }

            if (digits && at - from >= LongName)
            {
                told.Append('#');
                continue;
            }

            // No long name: its digits alone are marked, and what stopped it is taken as it is.
            for (var end = Math.Max(at, from + 1); from < end;)
            {
                if (!char.IsAsciiDigit(word[from]))
                {
                    told.Append(word[from++]);
                    continue;
                }

                told.Append('#');

                while (from < end && char.IsAsciiDigit(word[from]))
                {
                    from++;
                }
            }

            at = Math.Max(at, from);
        }
    }

    /// <summary>How long a name of hexadecimal digits is at the least to be one a run made up: a short commit's or a GUID's first part.</summary>
    private const int LongName = 7;

    /// <summary>One cause, and each red test of it.</summary>
    private sealed class Cause(string title, string where, string? said, FlowProofTest first, FlowProofLeg leg)
    {
        /// <summary>Each red test of it, with its leg, in the proof's order.</summary>
        public List<(FlowProofLeg Leg, FlowProofTest Test)> Tests { get; } = [];

        /// <summary>The issue, as its triage is given it.</summary>
        /// <param name="item">How the step's work item is said.</param>
        /// <param name="record">Where the proof is kept.</param>
        public FlowPreExistingReport Report(string item, string record)
        {
            var proved = Tests.TrueForAll(red => IsProved(red.Test));
            var held = Tests.GroupBy(red => red.Leg.Whole is not null ? $"leg '{red.Leg.Leg}'" : red.Test.Unit ?? red.Test.Test, StringComparer.Ordinal).Select(unit => unit.Count() == 1 ? unit.Key : $"{unit.Key} ({unit.Count()})");
            var legs = Tests.Select(red => red.Leg.Leg).Distinct(StringComparer.Ordinal).ToList();

            return new(
                title,
                $"{ReportText.Counted(Tests.Count, "red test")} on {ReportText.Listed(legs.Select(name => $"leg '{name}'"), "and")}, red without the changes of {item} too, by one cause. The first is {Named(leg, first)}."
                    + (said is null ? string.Empty : $" It says: {ReportText.Sentence(said.Trim())}")
                    + $" Held by: {string.Join(", ", held)}.",
                where,
                (proved ? "The engine's own runs proved it." : $"The engine's own runs show each red without the item's changes; of {ReportText.Counted(Tests.Count(red => !IsProved(red.Test)), "test")} it is not known whether another work item of this run broke it, so check it on the run's base commit.")
                    + $" {ReportText.Sentence(first.Why)} Every test of it, and each run: {record}",
                Blocks: false)
            {
                MetIn = proved ? 0 : null,
                Shown = [.. Tests.Select(red => new FlowRedTest(red.Leg.Leg, red.Leg.Whole is null ? red.Test.Test : null, red.Test.Unit))],
            };
        }
    }
}
