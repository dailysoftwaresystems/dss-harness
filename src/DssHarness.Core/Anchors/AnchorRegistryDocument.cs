using System.Text.RegularExpressions;
using DssHarness.Core.Text;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;

namespace DssHarness.Core.Anchors;

/// <summary>How serious a problem found in a registry is.</summary>
public enum AnchorFindingSeverity
{
    /// <summary>Rows exist that cannot be counted or placed: nothing can be trusted until it is fixed.</summary>
    Fatal,

    /// <summary>Every row was read, but the file will not render the way it reads.</summary>
    Warning,

    /// <summary>
    /// Every row was read and counted as it stands, but one may not say what its writer meant: reported, and failing
    /// nothing.
    /// </summary>
    Note,
}

/// <summary>A problem in the structure of a registry file.</summary>
/// <param name="LineNumber">One-based line the problem is at.</param>
/// <param name="Severity">Whether the problem stops the registry being trusted.</param>
/// <param name="Message">What is wrong, for a person.</param>
public sealed record AnchorDocumentFinding(int LineNumber, AnchorFindingSeverity Severity, string Message);

/// <summary>A registry with one change of its rows taken out by row, or why it could not be (<see cref="AnchorRegistryDocument.TakeOut"/>).</summary>
/// <param name="Text">The registry's text with the change taken out; null where none of its rows was in, or it could not be taken out.</param>
/// <param name="Untaken">Why the change cannot be taken out and leave every other row as it is; null where it could.</param>
public sealed record AnchorRowsTakenOut(string? Text, string? Untaken);

/// <summary>A registry file: its prose, its single anchor table, and the rows in it.</summary>
/// <remarks>
/// Tables are found by their header row, never by the heading above them. Rows are read from the
/// table, not matched line by line, so a row that has drifted out of its table would go unread; any
/// line that looks like an anchor row but belongs to no anchor table is therefore reported rather
/// than silently skipped. The file's own line endings are kept on every line it writes.
/// </remarks>
public sealed class AnchorRegistryDocument
{
    /// <summary>The header row every anchor table starts with.</summary>
    public const string TableHeader =
        $"| {AnchorCellNames.AnchorHeading} | {AnchorCellNames.PriorityHeading} | {AnchorCellNames.StatusHeading} | "
        + $"{AnchorCellNames.TriggerHeading} | {AnchorCellNames.ClosingHeading} | {AnchorCellNames.CrossRefsHeading} |";

    /// <summary>The separator row written under a new table's header.</summary>
    public const string SeparatorRow = "|---|---|---|---|---|---|";

    private readonly List<string> _lines;
    private readonly List<(int HeaderIndex, int EndIndex)> _tables;
    private readonly AnchorIdRules _rules;

    /// <summary>What each line changed since the file was read holds now, by its index; null for one taken out.</summary>
    private readonly Dictionary<int, string?> _changed = [];

    /// <summary>The rows added since at the table's end, in order; null for one taken out again.</summary>
    private readonly List<string?> _added = [];

    private AnchorRegistryDocument(
        List<string> lines,
        List<(int HeaderIndex, int EndIndex)> tables,
        IReadOnlyList<AnchorRow> rows,
        IReadOnlyList<AnchorDocumentFinding> findings,
        AnchorIdRules rules)
    {
        _rules = rules;
        _lines = lines;
        _tables = tables;
        Rows = rows;
        Findings = findings;
    }

    /// <summary>Every row of every anchor table, in file order, as the file was read.</summary>
    public IReadOnlyList<AnchorRow> Rows { get; }

    /// <summary>Structural problems, including a missing or duplicated anchor table.</summary>
    public IReadOnlyList<AnchorDocumentFinding> Findings { get; }

    /// <summary>Whether the file has no fatal finding, so every row it holds was read: see <see cref="EnsureSound"/>.</summary>
    public bool IsSound => !FatalFindings.Any();

    private IEnumerable<AnchorDocumentFinding> FatalFindings => Findings.Where(finding => finding.Severity == AnchorFindingSeverity.Fatal);

    /// <summary>Reads a registry file's text.</summary>
    public static AnchorRegistryDocument Parse(string text, AnchorIdRules rules)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rules);

        if (text.Length > 0 && text[0] == '﻿')
        {
            text = text[1..];
        }

        var lines = text.Split('\n').ToList();
        var tables = new List<(int HeaderIndex, int EndIndex)>();
        var rows = new List<AnchorRow>();
        var findings = new List<AnchorDocumentFinding>();
        var consumed = new HashSet<int>();

        var index = 0;
        while (index < lines.Count)
        {
            if (!IsTableLine(lines[index]) || index + 1 >= lines.Count || !Separator().IsMatch(lines[index + 1]))
            {
                index++;
                continue;
            }

            consumed.Add(index);
            consumed.Add(index + 1);

            var body = new List<int>();
            var end = ReadBody(lines, index + 2, body, consumed, findings);

            if (string.Equals(lines[index].Trim(), TableHeader, StringComparison.Ordinal))
            {
                tables.Add((index, end));

                foreach (var line in body)
                {
                    var pieces = AnchorCells.Split(lines[line]);
                    rows.Add(new AnchorRow(line, lines[line], pieces, pieces.Count > 1 ? rules.Identify(pieces[1]) : "<blank>"));
                }
            }
            else if (body.Any(line => HoldsAnchorId(lines[line], rules)))
            {
                // Another table holding anchor ids is where rows go to be missed: nothing counts
                // them, and nothing says so.
                findings.Add(new AnchorDocumentFinding(
                    index + 1,
                    AnchorFindingSeverity.Fatal,
                    "a table that is not the anchor table holds anchor rows, and they are counted by nothing: "
                    + AnchorCells.Collapse(lines[index])));
            }

            index = end;
        }

        for (var line = 0; line < lines.Count; line++)
        {
            if (!consumed.Contains(line) && IsTableLine(lines[line]) && HoldsAnchorId(lines[line], rules))
            {
                findings.Add(new AnchorDocumentFinding(
                    line + 1,
                    AnchorFindingSeverity.Fatal,
                    "an anchor row sits outside any table, so nothing reads it: "
                    + AnchorCells.Collapse(lines[line])));
            }
        }

        if (tables.Count == 0)
        {
            findings.Add(new AnchorDocumentFinding(
                1,
                AnchorFindingSeverity.Fatal,
                $"no anchor table: expected the header '{TableHeader}' followed by a separator row"));
        }
        else if (tables.Count > 1)
        {
            findings.Add(new AnchorDocumentFinding(
                tables[1].HeaderIndex + 1,
                AnchorFindingSeverity.Fatal,
                $"{tables.Count} anchor tables; a registry holds exactly one, or where a new row belongs would be a guess"));
        }

        return new AnchorRegistryDocument(lines, tables, rows, findings.OrderBy(finding => finding.LineNumber).ToList(), rules);
    }

    /// <summary>
    /// Refuses a file with any fatal finding: no anchor table, a second one, or an anchor row outside the
    /// anchor table. Read around, such a file could miscount an anchor or give it a second row, and
    /// nobody would be told.
    /// </summary>
    /// <exception cref="HarnessException">The file has a fatal finding.</exception>
    public void EnsureSound(string displayPath)
    {
        if (IsSound)
        {
            return;
        }

        var lines = new List<string>
        {
            $"'{displayPath}' is malformed, so no anchor is read from it or written to it until it is repaired:",
        };

        lines.AddRange(FatalFindings.Select(finding => $"  line {finding.LineNumber}: {finding.Message}"));
        lines.Add($"'{ToolPackage.Command} read-anchors --lint' lists every problem in both registries.");

        throw new HarnessException(HarnessExit.CommandFailed, string.Join(Environment.NewLine, lines));
    }

    /// <summary>The file's text, with every change made to it.</summary>
    public string ToText() => ToText(withTakenOut: false);

    /// <summary>
    /// The file's text with every change made to it, each row taken out of it standing still where
    /// <paramref name="withTakenOut"/> asks so: what is written before the registry the rows went to is.
    /// </summary>
    /// <param name="withTakenOut">Whether a row taken out is left as the file held it.</param>
    internal string ToText(bool withTakenOut)
        => _changed.Count == 0 && _added.Count == 0
            ? string.Join('\n', _lines)
            : Edited(withTakenOut ? _changed.Where(line => line.Value is not null).ToDictionary() : _changed, [.. _added.OfType<string>()]);

    /// <summary>
    /// The registry <paramref name="held"/> with one change of its rows taken out by row - each row <paramref name="after"/>
    /// holds otherwise than <paramref name="before"/>, by its id, never by the text beside it: a row it holds as the change
    /// left it goes back to what it was before - taken away where none was, put back at the table's end where the change
    /// took it away - and one it holds as it was before, or holds not where none was, was never in, or is out already. Every
    /// other row stays as it is, another's rows filed beside the change's among them. A row of the change it holds otherwise
    /// than either - changed by another since - cannot be taken out without theirs, and neither can a registry that is not
    /// read whole, or that holds one of the change's ids twice: nothing is then taken out, and why is said. An id held twice
    /// is weighed by all its rows, so a change of one of them is never read as none and left in. Each file is read once, and
    /// each row of the three looked up once: the one owner of taking a change of a registry's rows out of one.
    /// </summary>
    /// <param name="held">What the registry holds now.</param>
    /// <param name="before">The registry as the change's rows were weighed.</param>
    /// <param name="after">The registry with the change's rows applied.</param>
    /// <param name="rules">The repository's rules of an anchor id.</param>
    public static AnchorRowsTakenOut TakeOut(string held, string before, string after, AnchorIdRules rules)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(rules);

        var (now, was, made) = (Parse(held, rules), Parse(before, rules), Parse(after, rules));

        foreach (var (document, which) in new[] { (now, "the registry as it is held"), (was, "the registry before the change"), (made, "the registry the change made") })
        {
            if (document.FatalFindings.FirstOrDefault() is { } fatal)
            {
                return new AnchorRowsTakenOut(null, $"{which} is not read whole: line {fatal.LineNumber}: {fatal.Message}");
            }
        }

        var (nowRows, wasRows, madeRows) = (ById(now), ById(was), ById(made));
        var lines = new Dictionary<int, string?>();
        var putBack = new List<string>();

        foreach (var id in wasRows.Keys.Concat(madeRows.Keys).Distinct(AnchorIdMatch.Comparer))
        {
            var (wasLines, madeLines) = (LinesOf(wasRows, id), LinesOf(madeRows, id));

            if (wasLines.SequenceEqual(madeLines, StringComparer.Ordinal))
            {
                continue;
            }

            if (new[] { nowRows, wasRows, madeRows }.Any(rows => rows.TryGetValue(id, out var ofId) && ofId.Count > 1))
            {
                return new AnchorRowsTakenOut(null, $"a registry holds the row of '{id}' twice, so which is the change's is not known");
            }

            var (wasLine, madeLine) = (wasLines.SingleOrDefault(), madeLines.SingleOrDefault());
            var holds = nowRows.TryGetValue(id, out var nowHeld) ? nowHeld[0] : null;
            var heldLine = holds is null ? null : Unended(holds.RawLine);

            if (string.Equals(heldLine, wasLine, StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.Equals(heldLine, madeLine, StringComparison.Ordinal))
            {
                return new AnchorRowsTakenOut(null, $"the row of '{id}' was changed by another since the change was made, so it cannot be put back without theirs");
            }

            if (holds is null)
            {
                putBack.Add(wasLine!);
            }
            else
            {
                lines[holds.LineIndex] = wasLine is null ? null : wasLine + LineEndingOf(holds.RawLine);
            }
        }

        if (lines.Count == 0 && putBack.Count == 0)
        {
            return new AnchorRowsTakenOut(null, null);
        }

        var text = now.Edited(lines, putBack);

        return new AnchorRowsTakenOut(held.Length > 0 && held[0] == '\uFEFF' ? '\uFEFF' + text : text, null);
    }

    /// <summary>The rows of <paramref name="document"/> by their id, every row an id is held by, in file order.</summary>
    private static Dictionary<string, List<AnchorRow>> ById(AnchorRegistryDocument document)
    {
        var rows = new Dictionary<string, List<AnchorRow>>(AnchorIdMatch.Comparer);

        foreach (var row in document.Rows)
        {
            if (rows.TryGetValue(row.Id, out var held))
            {
                held.Add(row);
            }
            else
            {
                rows[row.Id] = [row];
            }
        }

        return rows;
    }

    /// <summary>
    /// The line of every row of <paramref name="id"/>, without its ending, in file order; none where there is none. An id
    /// held twice is weighed by all its rows, so a change of one of them is never read as no change.
    /// </summary>
    private static List<string> LinesOf(Dictionary<string, List<AnchorRow>> rows, string id) => rows.TryGetValue(id, out var held) ? held.ConvertAll(row => Unended(row.RawLine)) : [];

    /// <summary>A line without the carriage return a CRLF file leaves at its end.</summary>
    private static string Unended(string line) => line.EndsWith('\r') ? line[..^1] : line;

    /// <summary>
    /// The text with each line of <paramref name="lines"/> put in its place - taken away where it is null - and each of
    /// <paramref name="appended"/> at the anchor table's end, in one pass.
    /// </summary>
    private string Edited(Dictionary<int, string?> lines, List<string> appended)
    {
        var (header, end) = _tables[0];
        var text = new List<string>(_lines.Count + appended.Count);

        for (var at = 0; at <= _lines.Count; at++)
        {
            if (at == end)
            {
                text.AddRange(appended.Select(row => row + LineEndingOf(_lines[header])));
            }

            if (at == _lines.Count)
            {
                break;
            }

            if (!lines.TryGetValue(at, out var line))
            {
                text.Add(_lines[at]);
            }
            else if (line is not null)
            {
                text.Add(line);
            }
        }

        return string.Join('\n', text);
    }

    /// <summary>Appends a row at the end of the anchor table, after any added before it. Rows are never sorted.</summary>
    /// <returns>The row as it is held now, past every line the file was read with.</returns>
    internal AnchorRow AppendRow(string row)
    {
        _added.Add(row);
        return RowAt(_lines.Count + _added.Count - 1, row + LineEndingOf(_lines[_tables[0].HeaderIndex]));
    }

    /// <summary>Replaces a row's line, keeping that line's own ending.</summary>
    /// <returns>The row as it is held now.</returns>
    internal AnchorRow ReplaceRow(AnchorRow existing, string row)
    {
        if (existing.LineIndex >= _lines.Count)
        {
            _added[existing.LineIndex - _lines.Count] = row;
        }
        else
        {
            _changed[existing.LineIndex] = row + LineEndingOf(existing.RawLine);
        }

        return RowAt(existing.LineIndex, row + LineEndingOf(existing.RawLine));
    }

    /// <summary>Removes a row's line.</summary>
    internal void RemoveRow(AnchorRow existing)
    {
        if (existing.LineIndex >= _lines.Count)
        {
            _added[existing.LineIndex - _lines.Count] = null;
        }
        else
        {
            _changed[existing.LineIndex] = null;
        }
    }

    /// <summary>The row a line at <paramref name="index"/> holds: a line of the file by its place in it as read, one added past them all.</summary>
    private AnchorRow RowAt(int index, string line)
    {
        var pieces = AnchorCells.Split(line);
        return new AnchorRow(index, line, pieces, pieces.Count > 1 ? _rules.Identify(pieces[1]) : "<blank>");
    }

    /// <summary>
    /// Reads a table's body from <paramref name="start"/>, returning the index just past its last row.
    /// A whole-line HTML comment between rows is stepped over and reported: a markdown renderer ends the
    /// table there, but every row below it is still a row, and dropping them would undercount.
    /// </summary>
    private static int ReadBody(
        List<string> lines,
        int start,
        List<int> body,
        HashSet<int> consumed,
        List<AnchorDocumentFinding> findings)
    {
        var index = start;

        while (index < lines.Count)
        {
            if (IsTableLine(lines[index]))
            {
                body.Add(index);
                consumed.Add(index);
                index++;
                continue;
            }

            if (CommentOpen().IsMatch(lines[index]))
            {
                var close = index;
                while (close < lines.Count && !CommentClose().IsMatch(lines[close]))
                {
                    close++;
                }

                if (close + 1 < lines.Count && IsTableLine(lines[close + 1]))
                {
                    for (var line = index; line <= close; line++)
                    {
                        consumed.Add(line);
                    }

                    findings.Add(new AnchorDocumentFinding(
                        index + 1,
                        AnchorFindingSeverity.Warning,
                        "an HTML comment interrupts the table: the rows below it were read, but a markdown renderer shows them outside the table"));

                    index = close + 1;
                    continue;
                }
            }

            break;
        }

        return index;
    }

    private static bool IsTableLine(string line) => line.TrimStart().StartsWith('|');

    private static bool HoldsAnchorId(string line, AnchorIdRules rules)
    {
        var pieces = AnchorCells.Split(line);
        return pieces.Count > 2 && rules.ContainsId(pieces[1]);
    }

    private static string LineEndingOf(string line) => line.EndsWith('\r') ? "\r" : string.Empty;

    /// <summary>A table's separator row: pipes, dashes, colons and spaces alone.</summary>
    private static readonly Regex SeparatorRowPattern = LinearRegex.Compile(@"^\s*\|[\s:|-]+\|\s*$");

    /// <summary>A line that opens an HTML comment.</summary>
    private static readonly Regex CommentOpenPattern = LinearRegex.Compile(@"^\s*<!--");

    /// <summary>A line that closes an HTML comment.</summary>
    private static readonly Regex CommentClosePattern = LinearRegex.Compile(@"-->\s*$");

    private static Regex Separator() => SeparatorRowPattern;

    private static Regex CommentOpen() => CommentOpenPattern;

    private static Regex CommentClose() => CommentClosePattern;
}
