namespace DssHarness.Core.Codebase;

public sealed partial class GraphSitesSearch
{
    /// <summary>
    /// What of its data each of <paramref name="searches"/> finds <paramref name="text"/> to hold, in their order: every form and
    /// key path of them all sought at once, in one pass for each way a form is held (<see cref="HeldAmong"/>) - a word's, a
    /// selector's, a class list's, a name's a source writes with white space, an operator's - by the one search for many runs held
    /// whole (<see cref="EdgedRuns"/>), however many searches are asked: work linear in the text and the searches together, never
    /// a pass a search. What a deleted site's file is asked of all its symbols by, and the one search of a file's whole text: read
    /// by position from its file a block at a time, never made one string, so a form that runs across a line's end - an operator's
    /// sign on the line after its <c>operator</c> - is held as it is in a string of the text. Throws
    /// <see cref="CodeTextChangedException"/> where a block read again no longer decodes as the text's reading through found it,
    /// for the reader of the file to answer.
    /// </summary>
    /// <param name="text">A file's text, as the graph decodes it.</param>
    /// <param name="searches">The searches, each decided by the file (<see cref="OfFile(string, CodeText)"/>).</param>
    /// <exception cref="InvalidOperationException">A search is not decided by the file it is asked of (<see cref="Decided"/>).</exception>
    internal static IReadOnlyList<string?> HeldIn(CodeText text, IReadOnlyList<GraphSitesSearch> searches)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(searches);

        var held = new string?[searches.Count];

        // Searches folded alike see one text: the file's names' as its language compares them, and a literal's as it is written.
        foreach (var alike in Enumerable.Range(0, searches.Count).GroupBy(at => searches[at]._folding))
        {
            List<int> places = [.. alike];
            var sought = new Sought([.. places.Select(at => searches[at])]);
            var answers = alike.Key is { } names
                ? sought.In(new FoldedText<FileText>(new FileText(text), names))
                : sought.In(new FileText(text));

            for (var at = 0; at < places.Count; at++)
            {
                held[places[at]] = answers[at];
            }
        }

        return held;
    }

    /// <summary>
    /// What many searches folded alike seek, asked of a text at once (<see cref="HeldIn(CodeText, IReadOnlyList{GraphSitesSearch})"/>):
    /// the forms and key paths of them all, by the way each is held whole. Made once, and asked of any number of texts.
    /// </summary>
    private sealed class Sought
    {
        /// <summary>What stands in a run's place for its form where it is a key path: one found is said only where no form is.</summary>
        private const int KeyPath = int.MaxValue;

        /// <summary>How many searches are asked.</summary>
        private readonly int _searches;

        /// <summary>The forms and key paths held whole the same way, each with the search it is of and its form's place in it.</summary>
        private readonly IReadOnlyList<(EdgedRuns Runs, IReadOnlyList<(int Search, int Form)> Of)> _runs;

        /// <summary>What <paramref name="searches"/> seek, asked at once.</summary>
        /// <param name="searches">The searches, each folded as the others are.</param>
        public Sought(IReadOnlyList<GraphSitesSearch> searches)
        {
            _searches = searches.Count;
            List<(HeldAmong Among, string Text, int Search, int Form)> sought = [];

            for (var search = 0; search < searches.Count; search++)
            {
                searches[search].Undecided();

                for (var form = 0; form < searches[search]._words.Count; form++)
                {
                    var held = searches[search]._words[form];
                    sought.Add((held.Among, held.Text, search, form));
                }

                foreach (var spelt in searches[search]._spellings)
                {
                    sought.Add((HeldAmong.Word, spelt, search, KeyPath));
                }
            }

            _runs = [.. sought.GroupBy(run => run.Among).Select(alike => (new EdgedRuns(alike.Key, [.. alike.Select(run => run.Text)]), (IReadOnlyList<(int, int)>)[.. alike.Select(run => (run.Search, run.Form))]))];
        }

        /// <summary>
        /// What of its data each search finds <paramref name="text"/> to hold, in their order, the text's own span of it: its first
        /// form held, where it first stands, else the key path of it that begins first, the shortest of those; null where it holds none.
        /// </summary>
        /// <typeparam name="T">How the text is read.</typeparam>
        /// <param name="text">The text.</param>
        public IReadOnlyList<string?> In<T>(T text)
            where T : ISearchedText, allows ref struct
        {
            var first = new (int Form, long Begins, long End)?[_searches];

            foreach (var (runs, of) in _runs)
            {
                foreach (var (run, begins, end) in runs.In(text))
                {
                    var (search, form) = of[run];

                    if (first[search] is not { } found || (form, begins, end).CompareTo(found) < 0)
                    {
                        first[search] = (form, begins, end);
                    }
                }
            }

            var held = new string?[_searches];

            for (var search = 0; search < held.Length; search++)
            {
                held[search] = first[search] is { } found ? text.Slice(found.Begins, found.End) : null;
            }

            return held;
        }
    }
}
