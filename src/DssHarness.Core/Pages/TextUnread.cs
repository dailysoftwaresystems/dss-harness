using System.Globalization;
using DssHarness.Core.Results;

namespace DssHarness.Core.Pages;

/// <summary>
/// A file that does not read as its reader reads it - a text's pages, a log of records a line at a time - told by what it
/// is: the file, the line it stopped at where it reads a line at a time, and why; the one shape of the refusal, its
/// message <c>'&lt;file&gt;'[ line N] &lt;why&gt;</c>, carried by the refusal (<see cref="Refusal"/>, read back by
/// <see cref="Of(Exception)"/>) so whoever says it to an agent names the file as the agent is told where a file is, never by a path
/// the agent may not open.
/// </summary>
/// <param name="File">The file, absolute.</param>
/// <param name="Line">The line, from 1, it stopped at; null where it is not read a line at a time.</param>
/// <param name="Why">Why it does not read, said after the file and its line.</param>
public sealed record TextUnread(string File, long? Line, string Why)
{
    /// <summary>The key of a refusal's data that holds the file.</summary>
    private const string FileKey = "unread-file";

    /// <summary>The key of a refusal's data that holds the line, where there is one.</summary>
    private const string LineKey = "unread-line";

    /// <summary>The key of a refusal's data that holds why.</summary>
    private const string WhyKey = "unread-why";

    /// <summary>The refusal of the file: its message the file by its path, its line where there is one, and why - what it is told by kept in its data.</summary>
    /// <param name="inner">What its reader threw, where it threw one.</param>
    public InvalidDataException Refusal(Exception? inner = null)
    {
        var refusal = new InvalidDataException(SaidAs($"'{File}'"), inner);
        refusal.Data[FileKey] = File;
        refusal.Data[LineKey] = Line;
        refusal.Data[WhyKey] = Why;
        return refusal;
    }

    /// <summary>What <paramref name="refusal"/> says does not read, where it is a refusal of a file that does not read (<see cref="Refusal"/>); null where it is not.</summary>
    /// <param name="refusal">What a reader threw.</param>
    public static TextUnread? Of(Exception refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);

        return refusal.Data[FileKey] is string file && refusal.Data[WhyKey] is string why ? new TextUnread(file, refusal.Data[LineKey] as long?, why) : null;
    }

    /// <summary>
    /// Why a file does not read where its reader refused it in words of its own - a refusal of no shape this tells: in
    /// none of the reader's words, which may name any path, among them one the one told may not open.
    /// </summary>
    public const string ReaderRefused = "its reader refused what it holds";

    /// <summary><paramref name="file"/>, named to the one told before, and gone since: there is nothing of it to read.</summary>
    /// <param name="file">The file, absolute.</param>
    public static TextUnread Gone(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return new(file, Line: null, "is there no more");
    }

    /// <summary>
    /// What <paramref name="refusal"/> says does not read, as <see cref="Of(Exception)"/> reads it; where it is a refusal
    /// of no file in this shape, <paramref name="file"/>, the file that was being read: one the system failed reading
    /// (<see cref="KnownCauses.FileFailure"/>) by what failed it (<see cref="KeptAnswers.FailureSaid"/>), one its reader
    /// refused as refused by its reader (<see cref="ReaderRefused"/>) - never in either's words.
    /// </summary>
    /// <param name="refusal">What a reader threw.</param>
    /// <param name="file">The file that was being read, absolute.</param>
    public static TextUnread Of(Exception refusal, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return Of(refusal) ?? new TextUnread(file, Line: null, $"does not read: {(KnownCauses.FileFailure(refusal) ? KeptAnswers.FailureSaid(refusal, "reading it") : ReaderRefused)}");
    }

    /// <summary>The refusal with the file said as <paramref name="named"/>: where it is, as the one told is told where a file is.</summary>
    /// <param name="named">How the file is said.</param>
    public string SaidAs(string named)
    {
        ArgumentNullException.ThrowIfNull(named);

        return Line is { } at ? $"{named} line {at.ToString(CultureInfo.InvariantCulture)} {Why}" : $"{named} {Why}";
    }
}
