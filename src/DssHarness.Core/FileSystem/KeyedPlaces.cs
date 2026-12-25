namespace DssHarness.Core.FileSystem;

/// <summary>
/// Places held by their keys - each a whole path, keyed as a check that refuses compares it (<see cref="PathCase.Refusing"/>)
/// - as a tree of the keys of their names, each place with what is told of it: so which place a path is in, the innermost
/// where one is in another, and whether one is below or in a directory, is one walk down the tree along the path's names,
/// in steps linear in the path however many places there are and however deep; and a walk of a path a name at a time
/// carries where it stands in the tree with it (<see cref="Trail"/>), each name one step further down. A path is in a place
/// as a check that refuses weighs it (<see cref="PathCase.RefusingAtOrBelow"/>): its names begin with the place's - two
/// separators together no name between them (<see cref="Parts(RefusingKey)"/>), which only a path by a device's prefix keeps as it is
/// spelt, Windows making no such path whole.
/// </summary>
/// <typeparam name="T">What is told of each place.</typeparam>
internal sealed class KeyedPlaces<T>
    where T : class
{
    private readonly Node _top = new();

    /// <summary>Holds <paramref name="places"/>: for a key given more than once, what is told of it first.</summary>
    /// <param name="places">Each place's key, and what is told of it.</param>
    /// <param name="also">
    /// Directories - each a whole path's key - with another name each goes by in the one above it, keyed: a path is walked
    /// through one alike by either name, and so is a place's own key. None is a place for it.
    /// </param>
    public KeyedPlaces(IEnumerable<KeyValuePair<RefusingKey, T>> places, IEnumerable<(RefusingKey Directory, string Name)>? also = null)
    {
        ArgumentNullException.ThrowIfNull(places);

        // First, so a place whose own key has such a name is held where its other name leads.
        foreach (var (directory, name) in also ?? [])
        {
            var (above, at) = (_top, _top);

            foreach (var part in Parts(directory))
            {
                (above, at) = (at, at.Made(directory.Text[part]));
            }

            above.Also(name, at);
        }

        foreach (var (key, told) in places)
        {
            var way = new List<Node> { _top };

            foreach (var part in Parts(key))
            {
                way.Add(way[^1].Made(key.Text[part]));
            }

            way[^1].Told ??= told;

            // Each node above the place holds one below it, and the one it is in holds one in it.
            foreach (var above in way.Take(way.Count - 1))
            {
                above.HoldsBelow = true;
            }

            if (way.Count > 1)
            {
                way[^2].HoldsIn = true;
            }
        }
    }

    /// <summary>Whether no place is held.</summary>
    public bool IsEmpty => !_top.HoldsBelow && _top.Told is null;

    /// <summary>What is told of the place <paramref name="key"/> is in, or is - the innermost, where one is in another; null where it is in none.</summary>
    /// <param name="key">A whole path, keyed.</param>
    public T? Holding(RefusingKey key) => Along(key).Held;

    /// <summary>Whether a place is below <paramref name="key"/>, itself not among them.</summary>
    /// <param name="key">A whole path, keyed.</param>
    public bool AnyBelow(RefusingKey key) => Along(key).AnyBelow;

    /// <summary>Where the tree's top stands: where a path walked a name at a time from its root begins (<see cref="Trail.Then"/>).</summary>
    public Trail Start => new(_top, _top.Told);

    /// <summary>
    /// Where the tree's top stands for a path that is in the place <paramref name="held"/> is told of before any of its names
    /// is walked - one that holds the top itself, by another name of it: no place found below the top is outside it.
    /// </summary>
    /// <param name="held">What is told of that place; at least what is told of the top, where the top is a place.</param>
    public Trail StartIn(T? held) => new(_top, held ?? _top.Told);

    /// <summary>
    /// Where <paramref name="key"/> stands in the tree, walked down it a name at a time from its top - a step for each
    /// character of it read (<see cref="Work.Step"/>) - and no further once the tree holds nothing along it.
    /// </summary>
    /// <param name="key">A whole path, keyed.</param>
    private Trail Along(RefusingKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var trail = Start;

        foreach (var part in Parts(key))
        {
            if (trail.IsOff)
            {
                break;
            }

            trail = trail.Then(key.Text.AsSpan(part));
        }

        return trail;
    }

    /// <summary>
    /// Each name of <paramref name="key"/> in turn, where it stands in it: each run of it between separators, two together
    /// none between them, and one at either end none beyond it - the root <c>/</c> no name, and a share's two separators
    /// none, which no whole path's name begins otherwise. The one reading of a key's names here, a step for each character
    /// read (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="key">A whole path, keyed.</param>
    internal static IEnumerable<Range> Parts(RefusingKey key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return Parts(key.Text);
    }

    /// <summary>
    /// Each name of <paramref name="whole"/>, a whole path as it is spelt, in turn, where it stands in it: read as a key's
    /// names are (<see cref="Parts(RefusingKey)"/>), by the same one reading, so a name of the spelling and the same name of
    /// its key are found alike.
    /// </summary>
    /// <param name="whole">A whole path.</param>
    internal static IEnumerable<Range> Parts(string whole)
    {
        ArgumentNullException.ThrowIfNull(whole);

        var at = 0;

        while (at < whole.Length)
        {
            for (; at < whole.Length && PathContainment.IsSeparator(whole[at]); at++)
            {
                Work.Step();
            }

            var start = at;

            for (; at < whole.Length && !PathContainment.IsSeparator(whole[at]); at++)
            {
                Work.Step();
            }

            if (at > start)
            {
                yield return new Range(start, at);
            }
        }
    }

    /// <summary>
    /// Where a path stands in the tree, a name at a time: the node its names lead to - none once the tree holds nothing along
    /// them - and what is told of the innermost place it is in or is.
    /// </summary>
    internal readonly struct Trail
    {
        private readonly Node? _at;

        /// <summary>A trail at <paramref name="at"/>, in the place <paramref name="held"/> is told of.</summary>
        internal Trail(Node? at, T? held)
        {
            _at = at;
            Held = held;
        }

        /// <summary>What is told of the innermost place the path is in, or is; null where it is in none.</summary>
        public T? Held { get; }

        /// <summary>Whether the tree holds nothing along the path: nothing below it is any place, and none is below it.</summary>
        public bool IsOff => _at is null;

        /// <summary>Whether a place is below the path, itself not among them.</summary>
        public bool AnyBelow => _at is { HoldsBelow: true };

        /// <summary>Whether a place is in the path itself, by its last name.</summary>
        public bool AnyIn => _at is { HoldsIn: true };

        /// <summary>The trail one name further down: <paramref name="name"/>, keyed, with no separator in it - a step (<see cref="Work.Step"/>).</summary>
        /// <param name="name">The next name of the path, keyed.</param>
        public Trail Then(ReadOnlySpan<char> name)
        {
            Work.Step();

            var next = _at?.Named(name);

            return new Trail(next, next?.Told ?? Held);
        }
    }

    /// <summary>One name in the tree: the names below it, what is told of the place it is where it is one, and what is below it.</summary>
    internal sealed class Node
    {
        private Dictionary<string, Node>? _names;

        /// <summary>What is told of the place this is; null where it is none.</summary>
        public T? Told { get; set; }

        /// <summary>Whether a place is below this one.</summary>
        public bool HoldsBelow { get; set; }

        /// <summary>Whether a place is in this one, by its last name.</summary>
        public bool HoldsIn { get; set; }

        /// <summary>The node of <paramref name="name"/> below this one; null where the tree holds none.</summary>
        /// <param name="name">A name, keyed.</param>
        public Node? Named(ReadOnlySpan<char> name)
            => _names is { } names && names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var node) ? node : null;

        /// <summary>The node of <paramref name="name"/> below this one, made where the tree holds none.</summary>
        /// <param name="name">A name, keyed.</param>
        public Node Made(string name)
        {
            _names ??= new Dictionary<string, Node>(StringComparer.Ordinal);

            if (!_names.TryGetValue(name, out var node))
            {
                _names[name] = node = new Node();
            }

            return node;
        }

        /// <summary>Gives <paramref name="node"/>, one below this, the name <paramref name="name"/> beside its own; nothing where one has it.</summary>
        /// <param name="name">A name, keyed.</param>
        /// <param name="node">The node.</param>
        public void Also(string name, Node node) => _names?.TryAdd(name, node);
    }
}
