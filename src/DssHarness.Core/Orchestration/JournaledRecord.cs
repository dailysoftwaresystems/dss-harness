using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// A record of the store kept as a record written whole and a journal of lines after it (<see cref="IJournalLine"/>): what the
/// one owner of a record and its journal (<see cref="OrchestrationStore"/>) reads, judges and writes - the base's manifest of
/// the run's codebase graph, the index of its views and a resolver's record of a tree (the C# resolver's index) alike: whether a
/// writing is a line or the record whole, what its journal holds, the name a whole writing gives its journal, and which
/// lines a read takes on, each that one owner's alone. Its record names, first, the journal its lines carry
/// (<see cref="Journal"/>), made anew by each whole writing, so a line an earlier record's writing left is never read as one
/// of this record's; read, the journal is read first, then its record, and the record with each whole line of its own
/// journal taken on after it, one at a time (<see cref="Replaying"/>, <see cref="JournalLines.Replayed"/>), is what it holds.
/// </summary>
/// <typeparam name="TSelf">The record's own type.</typeparam>
/// <typeparam name="TLine">The type of its journal's lines.</typeparam>
internal interface IJournaledRecord<TSelf, TLine>
    where TSelf : class, IJournaledRecord<TSelf, TLine>
    where TLine : class, IJournalLine
{
    /// <summary>
    /// The name its journal's lines carry (<see cref="IJournalLine.Journal"/>), written first in its record and made anew by
    /// each whole writing; null for a record no line follows.
    /// </summary>
    string? Journal { get; }

    /// <summary>
    /// What names the writing it holds, whole or after lines: what a process holds it by, and is told the disk still holds
    /// by the names its writings put there, never by reading it again.
    /// </summary>
    string Writing { get; }

    /// <summary>What is wrong with it; null where nothing is.</summary>
    string? Problem();

    /// <summary>
    /// What takes the lines of its own journal on after it, one at a time in the order written (<see cref="IJournalReplay{TSelf, TLine}"/>):
    /// each held first to its own rule (<see cref="IJournalLine.Problem"/>) by the one reading of a record and its journal
    /// (<see cref="JournalLines.Replayed"/>), which alone picks the lines of its own journal and numbers them.
    /// </summary>
    IJournalReplay<TSelf, TLine> Replaying();
}

/// <summary>
/// A record as the lines of its own journal are taken on after it (<see cref="IJournaledRecord{TSelf, TLine}.Replaying"/>), one
/// at a time - a step each thing a line holds, never one for the rest of the record.
/// </summary>
/// <typeparam name="TSelf">The record's own type.</typeparam>
/// <typeparam name="TLine">The type of its journal's lines.</typeparam>
internal interface IJournalReplay<TSelf, TLine>
    where TSelf : class, IJournaledRecord<TSelf, TLine>
    where TLine : class, IJournalLine
{
    /// <summary>
    /// Takes <paramref name="line"/> on after the lines taken before it - one of the record's own journal, which its own rule
    /// finds nothing wrong with (<see cref="IJournalLine.Problem"/>): what is wrong with it as one that follows them, where
    /// it does not, and nothing of it is taken; null where nothing is.
    /// </summary>
    /// <param name="line">The line.</param>
    string? Take(TLine line);

    /// <summary>The record the lines taken on leave; with what is wrong with it (<paramref name="problem"/>) where it is none.</summary>
    /// <param name="problem">What is wrong with what the lines leave; null where nothing is.</param>
    TSelf Left(out string? problem);
}

/// <summary>
/// One line of a record's journal (<see cref="IJournaledRecord{TSelf, TLine}"/>): what one writing changed of the record after
/// the one before, appended whole and on the disk, a line at a time, with the name of the record whose journal it is and a
/// mark made anew for it, written last on it (<see cref="JournalLines.EndOf"/>).
/// </summary>
internal interface IJournalLine
{
    /// <summary>The name of the record whose journal it is (<see cref="IJournaledRecord{TSelf, TLine}.Journal"/>).</summary>
    string Journal { get; }

    /// <summary>
    /// A name made anew for this line (<see cref="JournalLines.MadeName"/>), written last on it: while it is the last line of
    /// its journal the journal ends with it, so whether a line followed it since is read from the journal's end alone.
    /// </summary>
    string Mark { get; }

    /// <summary>What it adds to its journal (<see cref="JournalLines.Takes"/>): itself and each entry it puts in or takes out.</summary>
    int Units { get; }

    /// <summary>What names the writing its record holds after it (<see cref="IJournaledRecord{TSelf, TLine}.Writing"/>).</summary>
    string Writing { get; }

    /// <summary>
    /// What is wrong with it of itself, whatever it follows - a mark no line is made with, a list it does not hold, a thing it
    /// holds that its record holds none of; null where nothing is. Asked by the one owner of a record and its journal as a
    /// line is appended and as it is read (<see cref="JournalLines.Replayed"/>), before what the record asks of a line that
    /// follows it.
    /// </summary>
    string? Problem();
}

/// <summary>
/// The rules every journal of a record keeps (<see cref="IJournaledRecord{TSelf, TLine}"/>), one place each: how a line's mark is
/// made and what the journal ends with while it is the last, and when a writing is a line rather than its record whole.
/// </summary>
internal static class JournalLines
{
    /// <summary>
    /// The member a record writes its journal's name under, first (<see cref="IJournaledRecord{TSelf, TLine}.Journal"/>): which
    /// whole writing left a record is read from its head alone, whatever its length (<see cref="JsonStateFile.FirstString"/>).
    /// </summary>
    public static readonly string JournalMember = JsonStateFile.MemberName(nameof(IJournalLine.Journal));

    /// <summary>
    /// A name made anew: a record's journal's at each whole writing (<see cref="IJournaledRecord{TSelf, TLine}.Journal"/>), and
    /// each line's mark (<see cref="IJournalLine.Mark"/>) - 32 lower-case hexadecimal digits, which no JSON text escapes.
    /// </summary>
    public static string MadeName() => Guid.NewGuid().ToString("N");

    /// <summary>What is wrong with <paramref name="mark"/> as a line's mark (<see cref="MadeName"/>); null where nothing is.</summary>
    /// <param name="mark">The mark a line says.</param>
    public static string? MarkProblem(string? mark)
        => mark is { Length: 32 } && mark.All(char.IsAsciiHexDigitLower) ? null
            : $"its mark is '{mark}', and a line's is 32 lower-case hexadecimal digits, made anew for it";

    /// <summary>
    /// The bytes a journal ends with while the line of <paramref name="mark"/> is its last, as the store appends it: its mark,
    /// written last on it with nothing a JSON text escapes, the line's close and its line feed - what tells, by the journal's
    /// last whole line alone, a torn line after it set aside, that no line followed it since.
    /// </summary>
    /// <param name="mark">The line's mark (<see cref="IJournalLine.Mark"/>).</param>
    public static byte[] EndOf(string mark)
        => Encoding.UTF8.GetBytes($",\"{JsonStateFile.MemberName(nameof(IJournalLine.Mark))}\":\"{mark}\"}}\n");

    /// <summary>
    /// Whether a writing is kept as a line of its journal: where the journal, holding <paramref name="journaled"/> already, holds
    /// no more than the record's <paramref name="size"/> once the line's <paramref name="units"/> are in; otherwise the record is
    /// written whole and its journal begun anew. So a whole writing of <c>n</c> follows lines that held more than <c>n</c> less
    /// what the last changed - each entry put in or taken out paid for once in the journal and once more, at most, in the
    /// record it is written whole into.
    /// </summary>
    /// <param name="journaled">What the journal on disk holds (<see cref="IJournalLine.Units"/> of each line).</param>
    /// <param name="units">What the line adds.</param>
    /// <param name="size">What the record holds once the line is in.</param>
    public static bool Takes(int journaled, int units, int size) => journaled + units <= size;

    /// <summary>
    /// <paramref name="record"/> with each line of its own journal after it (<paramref name="lines"/>, in the order written)
    /// taken on one at a time (<see cref="IJournaledRecord{TSelf, TLine}.Replaying"/>), each held first to its own rule
    /// (<see cref="IJournalLine.Problem"/>), then to what the record asks of a line that follows it; a line of another record's
    /// journal - a whole writing that stopped before it cleared the journal left it - never read as this one's, nor one after
    /// a record no line follows (<see cref="IJournaledRecord{TSelf, TLine}.Journal"/> none). The one reading of a record and
    /// its journal: the record itself, with why (<paramref name="problem"/>), where a line of its own does not follow what
    /// came before it - by its number in the journal, counted from 1 - or what they leave is no record.
    /// </summary>
    /// <param name="record">The record, as it is written whole.</param>
    /// <param name="lines">The lines of its journal.</param>
    /// <param name="problem">What is wrong with a line of its own, or with what they leave; null where nothing is.</param>
    public static TRecord Replayed<TRecord, TLine>(TRecord record, IReadOnlyList<TLine> lines, out string? problem)
        where TRecord : class, IJournaledRecord<TRecord, TLine>
        where TLine : class, IJournalLine
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(lines);

        var replay = record.Replaying();

        for (var at = 0; at < lines.Count; at++)
        {
            var line = lines[at];

            if (record.Journal is null || !string.Equals(line.Journal, record.Journal, StringComparison.Ordinal))
            {
                continue;
            }

            if ((line.Problem() ?? replay.Take(line)) is { } wrong)
            {
                problem = $"its journal's line {(at + 1).ToString(CultureInfo.InvariantCulture)}: {wrong}";
                return record;
            }
        }

        var left = replay.Left(out var broken);

        if (broken is not null)
        {
            problem = $"what its journal's lines leave: {broken}";
            return record;
        }

        problem = null;
        return left;
    }
}
