using System.Globalization;
using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Anchors;

/// <summary>
/// How an issue an agent files, changes or closes is kept as a row of the anchor registries: the one place its fields are
/// turned into a row's cells, and the id is made. Pure: it reads and writes nothing, and the registries' own door judges
/// what it makes.
/// </summary>
public static class IssueRows
{
    /// <summary>What opens, in a row's Trigger, the thing in the way of doing it now.</summary>
    private const string InTheWay = "In the way:";

    /// <summary>What opens, after it, what would lift it.</summary>
    private const string LiftedBy = "Lifted by:";

    /// <summary>How many characters of a title's digest are one segment of its id.</summary>
    private const int DigestSegment = 8;

    /// <summary>
    /// The id of an issue titled <paramref name="title"/>, or why it makes none: the prefix, then the title's words in
    /// capitals, letters with no accent. Of a title that says anything in another script the id holds the words in the
    /// letters A to Z, then the digest of every word, spelt in as many segments as the repository's ids take and two at least, so
    /// two titles the letters alone would make one are two. The title is read by the harness's own table of Unicode
    /// (<see cref="UnicodeFolding.Key"/>), never the machine's, so one title has one id on every system. Two issues of one
    /// title are one issue, by the one rule ids compare by (<see cref="AnchorIdMatch"/>).
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="rules">How the repository's ids are spelt.</param>
    public static (string? Id, string? Problem) IdOf(string title, AnchorIdRules rules)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(rules);

        var (latin, all) = (new List<string>(), new List<string>());
        var (word, whole) = (new StringBuilder(), new StringBuilder());
        var otherwise = false;

        static void Ended(StringBuilder ending, List<string> words)
        {
            if (ending.Length > 0)
            {
                words.Add(ending.ToString());
                ending.Clear();
            }
        }

        foreach (var letter in UnicodeFolding.Key(title).EnumerateRunes())
        {
            if (letter.IsAscii && (Rune.IsLetterOrDigit(letter) || letter.Value == '_'))
            {
                word.Append((char)Rune.ToUpperInvariant(letter).Value);
                whole.Append(letter);
            }
            else if (letter.Value is '\'' or '\u2019')
            {
                continue;
            }
            else if (Rune.GetUnicodeCategory(letter) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                // An accent of a letter A to Z is left out; a mark of another script's letter tells one word from another.
                if (whole.Length > 0 && !char.IsAscii(whole[^1]))
                {
                    whole.Append(letter);
                }
            }
            else if (!letter.IsAscii && Rune.IsLetterOrDigit(letter))
            {
                otherwise = true;
                Ended(word, latin);
                whole.Append(letter);
            }
            else
            {
                Ended(word, latin);
                Ended(whole, all);
            }
        }

        Ended(word, latin);
        Ended(whole, all);

        if (otherwise)
        {
            var digest = FileContentHash.OfText(string.Join(' ', all)).ToUpperInvariant();

            for (int segment = 0, most = Math.Max(2, rules.MinimumSegments - latin.Count); segment < most; segment++)
            {
                latin.Add(digest.Substring(segment * DigestSegment % digest.Length, DigestSegment));
            }
        }

        return latin.Count < rules.MinimumSegments
            ? (null, $"title must hold at least {ReportText.Counted(rules.MinimumSegments, "word")}, which the issue's id is made of: say in one short sentence what is wrong")
            : ($"{rules.Prefix}-{string.Join('-', latin)}", null);
    }

    /// <summary><paramref name="said"/> with each field <paramref name="change"/> gives in its place.</summary>
    /// <param name="said">What was said of an issue.</param>
    /// <param name="change">What changes of it.</param>
    internal static AgentIssueFields Over(AgentIssueFields said, AgentIssueFields change)
        => said with
        {
            Problem = change.Problem ?? said.Problem,
            Remaining = change.Remaining ?? said.Remaining,
            Priority = change.Priority ?? said.Priority,
            InTheWay = change.InTheWay ?? said.InTheWay,
            LiftedBy = change.LiftedBy ?? said.LiftedBy,
            WasThereBefore = change.WasThereBefore ?? said.WasThereBefore,
            Places = change.Places.Count > 0 ? change.Places : said.Places,
            RelatesTo = change.RelatesTo.Count > 0 ? change.RelatesTo : said.RelatesTo,
        };

    /// <summary>A stored row as one declared, cell for cell.</summary>
    /// <param name="row">The row.</param>
    public static AnchorRowDeclaration Declared(AnchorRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new AnchorRowDeclaration(row.Id, row.Status, row.Trigger, row.ClosingWork, row.CrossRefs) { Priority = row.Priority };
    }

    /// <summary>
    /// Whether <paramref name="trigger"/> says both what is in the way of doing its row's work now and what would lift it,
    /// each in words after its own opening, as an issue filed with both is kept.
    /// </summary>
    /// <param name="trigger">A row's Trigger.</param>
    public static bool SaysWhatIsInTheWay(string trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        var way = trigger.IndexOf(InTheWay, StringComparison.Ordinal);
        var lift = way < 0 ? -1 : trigger.IndexOf(LiftedBy, way + InTheWay.Length, StringComparison.Ordinal);

        return lift >= 0
            && trigger.AsSpan(way + InTheWay.Length, lift - way - InTheWay.Length).SaysAnything()
            && trigger.AsSpan(lift + LiftedBy.Length).SaysAnything();
    }

    /// <summary>What an issue is said to be, in one word or two, by its row's status.</summary>
    /// <param name="status">The status cell.</param>
    internal static string StateSaid(string status)
        => AnchorStatus.IsClosed(status) ? "closed"
            : AnchorStatus.TryParse(status, out var state) && state == AnchorState.Gated ? "waiting"
            : AnchorStatus.IsDisclosed(status) ? "there before"
            : "open";

    /// <summary>An issue's title, as its row says it: the first sentence of its Trigger, past the mark and the emphasis it may open with.</summary>
    /// <param name="trigger">The Trigger.</param>
    internal static string TitleOf(string trigger)
    {
        var plain = AnchorCells.StripDecoration(trigger);
        var start = 0;

        while (start < plain.Length && !char.IsLetterOrDigit(plain[start]))
        {
            start++;
        }

        var end = plain.IndexOf(". ", start, StringComparison.Ordinal);

        // A closed row's verdict comes before its title (Closed).
        if (end >= 0 && string.Equals(plain[start..end], "CLOSED", StringComparison.Ordinal))
        {
            start = end + 2;
            end = plain.IndexOf(". ", start, StringComparison.Ordinal);
        }

        return (end < 0 ? plain[start..] : plain[start..end]).TrimEnd('.', ' ');
    }

    /// <summary>The places a row's Cross-refs names, each the text between two backticks.</summary>
    /// <param name="crossRefs">The Cross-refs.</param>
    internal static IEnumerable<string> PlacesOf(string crossRefs) => crossRefs.Split('`').Where((_, index) => index % 2 == 1);

    /// <summary>What the registries' door finds wrong with an issue's row, in the words of an issue's fields and of nothing the repository keeps it as.</summary>
    /// <param name="problem">The problem.</param>
    internal static IEnumerable<string> InTheFieldsWords(AnchorDoorProblem problem)
        => problem switch
        {
            { Kind: AnchorDoorProblemKind.Cut, Cut: { } cut } => [$"{FieldsOf(cut.Heading)} holds " + cut.Kind switch
            {
                AnchorCutKind.IdAtALineEnd => $"an issue's id cut where a line ends ('{cut.Shown}'): keep every id whole on one line",
                AnchorCutKind.IdWithASpace => $"an issue's id with a space after one of its hyphens ('{cut.Shown}'): keep every id whole",
                AnchorCutKind.PathAtALineEnd => $"a path broken across a line after a '/' ('{cut.Shown}'): write every path whole on one line",
                _ => $"a path with a space after a '/' ('{cut.Shown}'): write every path whole",
            }],
            { Kind: AnchorDoorProblemKind.Unknown } => problem.Unknown.Select(cell =>
                $"{FieldsOf(cell.Heading)} names {string.Join(", ", cell.Ids)}, which is no issue the repository keeps and none you filed: correct the id, or say it in words"),
            { Kind: AnchorDoorProblemKind.Verdict } => [$"title opens with {AnchorStatus.ClosedMark}, which says the issue is closed: say in words what is wrong"],
            { Kind: AnchorDoorProblemKind.Value } => [$"a field is not one an issue takes: priority is one of {string.Join(", ", AnchorPriority.Bands)}, and title, problem and remaining say something"],
            _ => ["what the repository keeps of it does not read as one issue, which a person has to put right first: say so in your report"],
        };

    /// <summary>The fields of an issue the cell under <paramref name="heading"/> is made of.</summary>
    private static string FieldsOf(string heading)
        => heading == AnchorCellNames.TriggerHeading ? "title, problem, in_the_way or lifted_by"
            : heading == AnchorCellNames.ClosingHeading ? "remaining, done, shown_by or open_again"
            : "places or relates_to";

    /// <summary>What stands between two of the things a row's Cross-refs name.</summary>
    internal const string CrossRefSeparator = " · ";

    /// <summary>
    /// <paramref name="text"/> as a sentence a cell can store: a pipe after a backslash is written <c>[|]</c>, as a cell shows
    /// one on purpose, for the table escapes a pipe with that backslash. The agent is never told: how a table is written is
    /// no matter of an issue's.
    /// </summary>
    internal static string Cell(string text) => ReportText.Sentence(text.Replace(@"\|", @"\[|]", StringComparison.Ordinal));

    private static string? Waiting(AgentIssueFields fields)
        => fields is { InTheWay: { } way, LiftedBy: { } lift } ? $"{InTheWay} {Cell(way)} {LiftedBy} {Cell(lift)}" : null;

    /// <summary>What a Trigger says of <paramref name="fields"/>, a sentence or more for each it is given: its title, what is wrong, and what is in the way with what would lift it.</summary>
    /// <param name="fields">The fields.</param>
    internal static IEnumerable<string> TriggerSaid(AgentIssueFields fields)
        => new[] { fields.Title, fields.Problem }.OfType<string>().Select(Cell).Concat(new[] { Waiting(fields) }.OfType<string>());

    /// <summary>What a Closing work says of a close: what was done, and what shows it.</summary>
    /// <param name="closed">The close.</param>
    internal static string DoneSaid(AgentIssueClosed closed) => $"Done: {Cell(closed.Done)} Shown by: {Cell(closed.ShownBy)}";

    /// <summary>What a row's Cross-refs name of <paramref name="fields"/>: each place between two backticks, then each issue by its id.</summary>
    /// <param name="fields">The fields.</param>
    internal static IEnumerable<string> CrossRefsSaid(AgentIssueFields fields)
        => fields.Places.Select(place => $"`{PlaceSaid(place)}`").Concat(fields.RelatesTo.Select(id => id.Trim()));

    /// <summary>A place as a row spells it between its backticks, which <see cref="PlacesOf"/> gives back.</summary>
    /// <param name="place">The place as it was given.</param>
    internal static string PlaceSaid(string place)
        => place.Replace("`", string.Empty, StringComparison.Ordinal).Replace(@"\|", @"\[|]", StringComparison.Ordinal).Trim();

    /// <summary>Whether <paramref name="text"/> says anything: a letter or a digit of it.</summary>
    private static bool SaysAnything(this ReadOnlySpan<char> text)
    {
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character))
            {
                return true;
            }
        }

        return false;
    }
}
