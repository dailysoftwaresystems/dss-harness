namespace DssHarness.Core.Text;

/// <summary>
/// The one search for where any of many runs of items stands in a longer sequence, all of them at once (Aho and Corasick): a
/// tree of the runs' starts, each place of it with the longest shorter start it ends with, made once, and a match carried
/// along the sequence an item at a time (<see cref="Next"/>), so every place any run stands at is found in one pass however
/// the runs overlap and the items repeat - linear in the runs and the sequence, a step (<see cref="Work.Step"/>) for each item
/// looked at and each time a failed match is taken up again at a shorter start. A match is a number: the place of the tree
/// the sequence so far ends at, 0 where it ends with no start of any run. One run is <see cref="RunSearch{T}"/>'s. What a
/// sequence is is its caller's - a file's characters, its bytes, a text read with a mark where a word begins or ends - and its
/// items are told alike by their own equality (<see cref="EqualityComparer{T}.Default"/>).
/// </summary>
/// <typeparam name="T">What the runs and the sequence hold.</typeparam>
internal sealed class RunsSearch<T>
    where T : notnull
{
    /// <summary>Of each place, the place each item leads on to.</summary>
    private readonly List<Dictionary<T, int>> _next = [[]];

    /// <summary>Of each place, the place of the longest shorter start of a run the place's own items end with.</summary>
    private readonly int[] _shorter;

    /// <summary>Of each place, how many items lead to it.</summary>
    private readonly List<int> _depth = [0];

    /// <summary>Of each place, the longest run its items end with; -1 where they end with none.</summary>
    private readonly int[] _longest;

    /// <summary>Of each place, the runs that end there whole, by their places among the runs asked.</summary>
    private readonly List<List<int>?> _whole = [null];

    /// <summary>The search for <paramref name="runs"/>.</summary>
    /// <param name="runs">What is sought, each one item at least.</param>
    public RunsSearch(IReadOnlyList<ReadOnlyMemory<T>> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);

        for (var run = 0; run < runs.Count; run++)
        {
            if (runs[run].IsEmpty)
            {
                throw new ArgumentException("A run holds one item at least.", nameof(runs));
            }

            var place = 0;

            foreach (var item in runs[run].Span)
            {
                Work.Step();

                if (!_next[place].TryGetValue(item, out var to))
                {
                    to = _next.Count;
                    _next[place][item] = to;
                    _next.Add([]);
                    _depth.Add(_depth[place] + 1);
                    _whole.Add(null);
                }

                place = to;
            }

            (_whole[place] ??= []).Add(run);
        }

        _shorter = new int[_next.Count];
        _longest = new int[_next.Count];
        _longest[0] = -1;

        // Each place after every shorter one, so the shorter start a place falls back to is known before it.
        var waiting = new Queue<int>();
        waiting.Enqueue(0);

        while (waiting.TryDequeue(out var place))
        {
            foreach (var (item, to) in _next[place])
            {
                Work.Step();
                _shorter[to] = place == 0 ? 0 : Next(_shorter[place], item);
                _longest[to] = _whole[to] is [var own, ..] ? own : _longest[_shorter[to]];
                waiting.Enqueue(to);
            }
        }
    }

    /// <summary>
    /// What a sequence of this search tells the runs it holds by (<see cref="Ended"/>), made for it and kept by its caller - one
    /// for each sequence read at once - and let go place by place as the next sequence starts (<see cref="Marks.Reset"/>).
    /// </summary>
    public Marks NewMarks() => new(this);

    /// <summary>
    /// The match once <paramref name="item"/> follows a sequence whose match was <paramref name="matched"/>: the longest start of
    /// a run the sequence then ends with. A step for the item, and one each time the match falls back to a shorter start.
    /// </summary>
    /// <param name="matched">What this answered for the item before; 0 at the sequence's start.</param>
    /// <param name="item">The sequence's next item.</param>
    public int Next(int matched, T item)
    {
        Work.Step();

        while (true)
        {
            if (_next[matched].TryGetValue(item, out var to))
            {
                return to;
            }

            if (matched == 0)
            {
                return 0;
            }

            Work.Step();
            matched = _shorter[matched];
        }
    }

    /// <summary>The longest run a sequence whose match is <paramref name="matched"/> ends with, by its place among the runs asked; -1 where it ends with none.</summary>
    /// <param name="matched">A match <see cref="Next"/> answered.</param>
    public int Longest(int matched) => _longest[matched];

    /// <summary>
    /// The match of the longest shorter start of a run that a sequence whose match is <paramref name="matched"/> ends with: what
    /// it ends with but the items of its own place - so <see cref="Longest"/> of it is the longest run that ends there and is
    /// shorter than the match's own; 0 where it ends with none.
    /// </summary>
    /// <param name="matched">A match <see cref="Next"/> answered.</param>
    public int Shorter(int matched) => _shorter[matched];

    /// <summary>How many items of a run a sequence whose match is <paramref name="matched"/> ends with.</summary>
    /// <param name="matched">A match <see cref="Next"/> answered.</param>
    public int Depth(int matched) => _depth[matched];

    /// <summary>
    /// Adds to <paramref name="ended"/> every run a sequence whose match is <paramref name="matched"/> ends with that no match
    /// before it told of - by <paramref name="marks"/>, this search's (<see cref="NewMarks"/>), kept by the caller across the
    /// sequence - by its place among the runs asked: each place gone through once a sequence, a step, so what every run's first
    /// place is costs no more than the sequence and the runs.
    /// </summary>
    /// <param name="matched">A match <see cref="Next"/> answered.</param>
    /// <param name="marks">What the sequence's matches before told of, made by this search.</param>
    /// <param name="ended">Where the runs told of are added, in the order they end in.</param>
    public void Ended(int matched, Marks marks, List<int> ended)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(ended);

        if (!ReferenceEquals(marks.Search, this))
        {
            throw new ArgumentException("The marks are another search's.", nameof(marks));
        }

        // A place told of has had every shorter start it ends with told of, which it falls back to.
        for (var place = matched; place != 0 && marks.Mark(place); place = _shorter[place])
        {
            Work.Step();

            if (_whole[place] is { } whole)
            {
                ended.AddRange(whole);
            }
        }
    }

    /// <summary>
    /// What one sequence of a search tells the runs it holds by (<see cref="Ended"/>): of each place of the search, whether a
    /// match before told of the runs it ends with, and the places told of, let go one by one as the next sequence starts
    /// (<see cref="Reset"/>) - so a sequence costs its own matches, never every place of the search.
    /// </summary>
    public sealed class Marks
    {
        /// <summary>Of each place of the search, whether a match before in this sequence told of the runs it ends with.</summary>
        private readonly bool[] _told;

        /// <summary>The places told of in this sequence, in the order they were.</summary>
        private readonly List<int> _marked = [];

        /// <summary>The marks of a sequence of <paramref name="search"/>.</summary>
        /// <param name="search">The search they are made for.</param>
        internal Marks(RunsSearch<T> search) => (Search, _told) = (search, new bool[search._next.Count]);

        /// <summary>The search they are made for.</summary>
        internal RunsSearch<T> Search { get; }

        /// <summary>Lets go every place this sequence told of, place by place, for the next sequence.</summary>
        public void Reset()
        {
            foreach (var place in _marked)
            {
                _told[place] = false;
            }

            _marked.Clear();
        }

        /// <summary>Marks <paramref name="place"/> told of: whether no match before in this sequence had.</summary>
        /// <param name="place">A place of the search.</param>
        internal bool Mark(int place)
        {
            if (_told[place])
            {
                return false;
            }

            _told[place] = true;
            _marked.Add(place);
            return true;
        }
    }
}
