using DssHarness.Core.Codebase.Languages.Scanning;
using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The marks of what a scanned file leaves open - a bracket or a string that never closes, which its language refuses and
/// a file being edited may hold - so that what follows is told to be read as held in the one, or as the other's text, and
/// not for what it is.
/// </summary>
internal static class UnclosedMarks
{
    /// <summary>
    /// Marks dynamic and unread (<see cref="ExtractDynamic.Unread"/>), once each, every line of <paramref name="scan"/> a
    /// bracket that never closes opens on, and every line a string that never closes begins on - a string that the line it begins on
    /// ended, by a kind of its own: what it takes in is the rest of that line, and what follows the line is read for what it is. One
    /// that went on past its line - by a backslash, or by a line break within a value it holds - takes in more, and is of the first kind.
    /// </summary>
    /// <param name="extract">The file's extract.</param>
    /// <param name="scan">The file's text.</param>
    /// <param name="kind">The kind of each mark, which the language's help tells the limit by.</param>
    /// <param name="onItsLine">
    /// The kind of the mark of a string the line it begins on ended, whose limit stands for its own line alone
    /// (<see cref="CodeGraphLimit.StandsAlone"/>); null in a language whose strings all go on past their line.
    /// </param>
    public static void Add(ScanExtract extract, ScannedText scan, string kind, string? onItsLine = null)
    {
        var marked = new HashSet<int>();

        for (var at = 0; at < scan.Count; at++)
        {
            var bracket = scan.Opens(at) && scan.Match(at) < 0;

            if ((bracket || scan.LeftOpen(at)) && marked.Add(scan[at].Line))
            {
                var lineEnded = !bracket && onItsLine is not null && scan[at].EndLine == scan[at].Line && scan[at].End < scan.Source.Length;

                extract.Dynamic(
                    scan[at].Line,
                    bracket ? "a bracket that never closes: what follows it is read as held in it"
                        : lineEnded ? "a string that never closes on its line: the rest of the line is read as its text"
                        : "a string that never closes: what follows its quote is read as its text",
                    lineEnded ? onItsLine! : kind,
                    unread: true);
            }
        }
    }
}
