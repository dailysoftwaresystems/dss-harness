using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>What one leg ran for the changes, as a reader is told it.</summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Choice">What was chosen of it; <see langword="null"/> where nothing was, or that could not be told (<paramref name="Untold"/>).</param>
/// <param name="Ask">What chose it, which holds the way to each test; <see langword="null"/> where it is not kept.</param>
/// <param name="Untold">Why there is no choice to tell; <see langword="null"/> where there is one.</param>
public sealed record AffectedChoice(string Leg, AffectedLeg? Choice, AffectedAsk? Ask, string? Untold = null)
{
    /// <summary>Why what chose it is kept and could not be read, so each test is told by its unit's way; <see langword="null"/> where it was read, or none is kept.</summary>
    public string? AskUnread { get; init; }

    /// <summary>Whose choice each unit was that the run's work items kept on the leg (<see cref="AffectedSources.Kept"/>), by the unit's name; <see langword="null"/> where that is not told.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? KeptBy { get; init; }
}

/// <summary>A page of the list (<see cref="AffectedChoices.Read"/>).</summary>
/// <param name="Part">Its lines, each one JSON object, and where the next page begins.</param>
/// <param name="Text">The same lines as a person reads them.</param>
public sealed record AffectedPage(LogPart Part, IReadOnlyList<string> Text);

/// <summary>
/// The tests chosen for the changes as a list read a page at a time, whoever asks and whatever kept the choices - a run's
/// legs, a workflow step's: for each leg a line that says how many were chosen of how many, or that it ran whole and why;
/// then a line for each test, with the changed member that brought it and the way between them; and one for each unit
/// something else than a test brought. It is made of the records and kept nowhere, so its place is told by its own text
/// (<see cref="LogCursor"/>): a list that is no longer the one a page was read of is refused, never read on from.
/// </summary>
public static class AffectedChoices
{
    /// <summary>Reads a page.</summary>
    /// <param name="named">What the list is of, as a refusal names it.</param>
    /// <param name="legs">Each leg's choice, in the order told.</param>
    /// <param name="from">Where an earlier page ended (<see cref="LogPart.Next"/>); <see langword="null"/> for the start.</param>
    /// <param name="lines">The most lines asked for; <see langword="null"/> for every one there is.</param>
    /// <exception cref="HarnessException">
    /// <paramref name="from"/> is no place to read on from (<see cref="HarnessExit.UsageError"/>), or the list is not the one it
    /// was read of (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    public static AffectedPage Read(string named, IReadOnlyList<AffectedChoice> legs, string? from = null, int? lines = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(named);
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentOutOfRangeException.ThrowIfLessThan(lines ?? 1, 1);

        var cursor = LogCursor.Start;

        if (from is not null && !LogCursor.TryParse(from, out cursor))
        {
            throw new HarnessException(HarnessExit.UsageError, $"'{from}' is no place to read on from: give the 'next' an earlier reading of the same list answered.");
        }

        var (read, text) = (new List<string>(), new List<string>());
        var (place, mark, more, met) = (default(LogPlace), (LogLineMark?)null, false, cursor.Last is null);

        // The mark is of every line up to the place, not of the last alone: records said anew may move an earlier line and
        // leave the last as it was, which a log, only ever added to, never does.
        using var told = new RunningHash();

        foreach (var line in legs.SelectMany(LinesOf))
        {
            if (met && read.Count == lines)
            {
                more = true;
                break;
            }

            Work.Step();

            var json = JsonSerializer.Serialize(line, ReportJson.LineOptions);
            var bytes = Encoding.UTF8.GetBytes(json + "\n");

            told.Append(bytes);
            mark = new LogLineMark(place.Bytes, told.Current(), LogId.None);
            place = new LogPlace(place.Bytes + bytes.Length, place.Lines + 1);

            if (met)
            {
                read.Add(json);
                text.Add(line.Text());
            }
            else if (place.Lines == cursor.Place.Lines)
            {
                met = place == cursor.Place && mark == cursor.Last;

                if (!met)
                {
                    break;
                }
            }
        }

        return met
            ? new AffectedPage(new LogPart(read, place.Lines - read.Count + 1, new LogCursor(place, mark).ToString(), more), text)
            : throw new HarnessException(HarnessExit.Refused, $"The tests chosen for {named} are not those '{from}' was read of: they were chosen again since, or it is of another list. Nothing is read on from there: read them from the start.");
    }

    /// <summary>What chose the tests, as the first of <paramref name="files"/> that is there keeps it.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="files">Where it may be kept, the nearest first.</param>
    /// <returns>It, or why the one kept could not be read; neither where none is kept.</returns>
    public static (AffectedAsk? Ask, string? Unread) AskIn(IFileSystem fileSystem, params IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(files);

        foreach (var file in files)
        {
            try
            {
                var ask = JsonStateFile.Read<AffectedAsk>(fileSystem, file);

                return ask is null ? (null, $"'{file}' holds nothing") : ask.Problem() is { } problem ? (null, $"'{file}': {problem}") : (ask, null);
            }
            catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception unread) when (unread is JsonException || KnownCauses.FileFailure(unread))
            {
                return (null, $"'{file}': {unread.Message.TrimEnd('.')}");
            }
        }

        return (null, null);
    }

    /// <summary>The lines of one leg: its own, then a line for each test of each unit chosen, or for the unit where no test brought it.</summary>
    private static IEnumerable<ChoiceLine> LinesOf(AffectedChoice leg)
    {
        if (leg.Choice is not { } choice)
        {
            yield return new ChoiceLine(leg.Leg) { Said = leg.Untold ?? "nothing was chosen of its tests: it was given no changes to choose by" };
            yield break;
        }

        yield return new ChoiceLine(leg.Leg) { Said = choice.Describe() + (leg.AskUnread is { } unread ? $"; what chose them could not be read, so each is told by the way to its unit: {unread}" : string.Empty), Chosen = choice.ChosenTests, Listed = choice.ListedTests, Whole = choice.Whole };

        var reaches = new Dictionary<string, AffectedReach>(StringComparer.Ordinal);

        foreach (var reach in leg.Ask?.Answer.Tests ?? [])
        {
            reaches.TryAdd(reach.Test.Id, reach);
        }

        foreach (var unit in choice.Units)
        {
            // One that runs a program the changes come to, which is no test the graph knows: the way to it is its own.
            if (unit is { Tests.Count: 0, Changes.Count: > 0, Path: [var first, ..] })
            {
                yield return new ChoiceLine(leg.Leg)
                {
                    Unit = unit.Name,
                    Changed = $"{first.Name} {first.Said}",
                    In = unit.Changes.FirstOrDefault(change => change.Id == first.Id)?.Path,
                    Way = [.. unit.Path.Skip(1).Select(step => $"{step.Name} {step.Said}")],
                };
                continue;
            }

            if (unit.Tests.Count == 0)
            {
                yield return new ChoiceLine(leg.Leg) { Unit = unit.Name, Why = WhyOf(leg, unit) };
                continue;
            }

            foreach (var test in unit.Tests)
            {
                var reach = reaches.GetValueOrDefault(test);
                var path = reach?.Path ?? unit.Path;
                var changed = path.Count > 0 ? path[0] : null;

                yield return new ChoiceLine(leg.Leg)
                {
                    Unit = unit.Name,
                    Test = reach?.Test.Qualified ?? test,
                    Changed = changed is null ? null : $"{changed.Name} {changed.Said}",
                    In = changed is null ? null : (reach?.Changes ?? unit.Changes).FirstOrDefault(change => change.Id == changed.Id)?.Path,
                    Way = path.Count > 1 ? [.. path.Skip(1).Select(step => $"{step.Name} {step.Said}")] : null,
                    Why = path.Count == 0 ? WhyOf(leg, unit) : null,
                };
            }
        }
    }

    /// <summary>Why a unit runs that no way from a change is told for.</summary>
    private static string WhyOf(AffectedChoice leg, AffectedUnit unit) => unit.Source switch
    {
        AffectedSources.Named => "it was named",
        AffectedSources.Kept when leg.KeptBy?.GetValueOrDefault(unit.Name) is { } by => $"{ReportText.Listed(by, "and")} kept it",
        AffectedSources.Kept => "a work item of the run kept it",
        AffectedSources.Again => "it is run again for a red test",
        AffectedSources.Asked => "it was asked for by name",
        AffectedSources.Filter => "a filter as a person wrote it selects it",
        _ => "it runs in one process with one that is chosen",
    };

    /// <summary>One line of the list; what does not apply to it is left out.</summary>
    /// <param name="Leg">The leg.</param>
    private sealed record ChoiceLine(string Leg)
    {
        /// <summary>Of the leg's own line, what was chosen of it, or why nothing is told.</summary>
        public string? Said { get; init; }

        /// <summary>How many tests run; null where its runner lists none by name, and where the leg runs whole.</summary>
        public long? Chosen { get; init; }

        /// <summary>Of how many.</summary>
        public long? Listed { get; init; }

        /// <summary>Whether every test of the leg runs.</summary>
        public bool? Whole { get; init; }

        /// <summary>The unit the leg's runner is given to run the test.</summary>
        public string? Unit { get; init; }

        /// <summary>The test.</summary>
        public string? Test { get; init; }

        /// <summary>The member that brought it, and what became of it.</summary>
        public string? Changed { get; init; }

        /// <summary>The file of the change.</summary>
        public string? In { get; init; }

        /// <summary>Each step from the changed member to the test.</summary>
        public IReadOnlyList<string>? Way { get; init; }

        /// <summary>Why the unit runs, where no change's way to a test of it is told.</summary>
        public string? Why { get; init; }

        /// <summary>The line as a person reads it.</summary>
        public string Text()
        {
            var told = Said
                ?? $"{Test ?? Unit}: "
                    + (Changed is null ? Why : Changed + (In is null ? string.Empty : $" in '{In}'") + (Way is null ? string.Empty : $"; {string.Join("; ", Way)}"));

            return ReportText.Printable($"{Leg}  {told}");
        }
    }
}
