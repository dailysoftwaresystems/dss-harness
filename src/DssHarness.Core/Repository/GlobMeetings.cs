namespace DssHarness.Core.Repository;

/// <summary>
/// Which lists of patterns meet - some path matched by a pattern of one and a pattern of another (<see cref="GlobPattern.Overlaps"/>) -
/// and at which pair: the one owner of the question a plan's check asks of its work items' paths, no file written by two.
/// </summary>
/// <remarks>
/// Every pattern goes once into a tree of names by its leading names written out (<see cref="GlobPattern.Literal"/>, asked
/// once of it, each name a step): two patterns whose leading names part at a place both write out match no path alike, so
/// only two on one way down the tree - at one node, or one above the other - and of two lists meet, and a pattern never
/// meets one of its own list's. Two that each name a path written out (<see cref="GlobPattern.NamesAPath"/>) meet wherever
/// they stand so, told by the tree with no matching, and are settled by list, not by pattern: going up the tree, each node
/// holds the first of each list's such patterns beneath it or at it in the order written, and each list with one at the node
/// is settled there once with each other list holding one there or beneath - the first of its own at the node with that
/// first of the other's, the pair a look through every pair would find - so a path one list names beneath a node other lists
/// name is taken up into that list's one first, never weighed against each of theirs. Of each list, its patterns that name
/// no path written out - holding a wildcard anywhere but a last <c>**</c>, or not anchored - are weighed against every
/// pattern of another list on their way down the tree, and every pattern written out beneath one against it, matched
/// spelling against spelling; one not anchored stands at the root, above every other. The bound of it all is an exception
/// to the linear rule the owner named (2026-12-21): the length and the number of the paths, however often one list or
/// another names one again, and for each node of the tree the lists with a path at it times the lists there or beneath it -
/// a step for each two lists that meet, at each node where both stand or one above the other - at worst <c>n x m^2</c>, for
/// m lists naming the same n files; and each wildcard and each unanchored pattern against those of its way down the tree.
/// Where one list alone is weighed against the others (<c>against</c>), two lists apart from it never are, nor two patterns
/// of one list: so the paths an item owns are weighed against each path a hold holds, or against the item's own forbidden
/// paths, a list at a node settled with that one list alone.
/// </remarks>
internal static class GlobMeetings
{
    /// <summary>
    /// The lists of <paramref name="lists"/> that meet, each pair by its places in <paramref name="lists"/>, the first before
    /// the second, with the first pair of their patterns that meets in the order written: the first pattern of the first list
    /// that meets one of the second, and the first of the second's it meets - as a look through every pair would find it.
    /// </summary>
    /// <param name="lists">The lists, each its patterns in the order written.</param>
    /// <param name="comparison">How names are compared: the case rule of the tree the paths would be in.</param>
    /// <param name="against">
    /// The place of the one list every other is weighed against, and only against: two others are never weighed, and
    /// none of their pairs is answered; null where every two lists are.
    /// </param>
    public static IReadOnlyDictionary<(int First, int Second), (int Mine, int Theirs)> FirstOf(IReadOnlyList<IReadOnlyList<GlobPattern>> lists, StringComparison comparison, int? against = null)
    {
        ArgumentNullException.ThrowIfNull(lists);

        var names = GlobPattern.NamesAlike(comparison);
        var root = new Node(names);

        for (var list = 0; list < lists.Count; list++)
        {
            for (var at = 0; at < lists[list].Count; at++)
            {
                var pattern = lists[list][at];
                var node = root;

                foreach (var name in pattern.Literal)
                {
                    Work.Step();
                    node = node.Below(name);
                }

                node.Here.Add((list, at, pattern));
            }
        }

        // Down the tree on a stack of its own, the patterns of the way down from the root held as it goes, by list: each
        // pattern weighed against those above it and before it at its node, of another list, that hold a wildcard or are not
        // anchored - and against every one, where it is such itself. Up the tree as each node is left, the lists naming a
        // path written out there settled with those naming one there or beneath.
        var firsts = new Dictionary<(int First, int Second), (int Mine, int Theirs)>();
        var way = new Way();
        var pending = new Stack<(Node Node, bool Left)>([(root, false)]);

        while (pending.TryPop(out var visit))
        {
            Work.Step();

            if (visit.Left)
            {
                way.Leave(visit.Node.Here);
                Settle(visit.Node);
                continue;
            }

            foreach (var deep in visit.Node.Here)
            {
                foreach (var shallow in way.WeighedWith(deep, against))
                {
                    Weigh(shallow, deep);
                }

                way.Add(deep);
            }

            pending.Push((visit.Node, true));

            foreach (var below in visit.Node.Children.Values)
            {
                pending.Push((below, false));
            }
        }

        return firsts;

        // The lists naming a path written out at the node, each by the first of its such there in the order written, settled
        // with each other list naming one at the node or beneath it, by its first such there: of the list weighed against
        // alone, for any other, where there is one. The node then holds the firsts beneath it and at it for the node above,
        // the largest of its children's taken whole and the others' put in it.
        void Settle(Node node)
        {
            var mine = new Dictionary<int, int>();

            foreach (var entry in node.Here)
            {
                Work.Step();

                if (entry.Pattern.NamesAPath && !(mine.TryGetValue(entry.List, out var first) && first < entry.At))
                {
                    mine[entry.List] = entry.At;
                }
            }

            var beneath = node.Children.Values.Select(below => below.Beneath!).MaxBy(held => held.Count) ?? [];

            foreach (var below in node.Children.Values)
            {
                if (below.Beneath != beneath)
                {
                    foreach (var (list, at) in below.Beneath!)
                    {
                        Work.Step();
                        Lower(beneath, list, at);
                    }
                }

                below.Beneath = null;
            }

            foreach (var (list, at) in mine)
            {
                Work.Step();
                Lower(beneath, list, at);
            }

            foreach (var (list, at) in mine)
            {
                if (against is { } one && one != list)
                {
                    Work.Step();

                    if (beneath.TryGetValue(one, out var theirs))
                    {
                        Meet((list, at), (one, theirs));
                    }

                    continue;
                }

                foreach (var (other, theirs) in beneath)
                {
                    Work.Step();

                    if (other != list)
                    {
                        Meet((list, at), (other, theirs));
                    }
                }
            }

            node.Beneath = beneath;
        }

        // Two patterns on one way, one of them naming no path written out, matched the first list's against the second's.
        void Weigh((int List, int At, GlobPattern Pattern) shallow, (int List, int At, GlobPattern Pattern) deep)
        {
            var (first, second) = shallow.List < deep.List ? (shallow, deep) : (deep, shallow);

            if (first.Pattern.Overlaps(second.Pattern, comparison))
            {
                Meet((first.List, first.At), (second.List, second.At));
            }
        }

        // A pair that meets, kept where it is the first of its two lists' in the order written.
        void Meet((int List, int At) one, (int List, int At) other)
        {
            var (first, second) = one.List < other.List ? (one, other) : (other, one);

            if (!firsts.TryGetValue((first.List, second.List), out var found) || (first.At, second.At).CompareTo(found) < 0)
            {
                firsts[(first.List, second.List)] = (first.At, second.At);
            }
        }

        // Holds at for list where it comes before the one held for it, or none is.
        static void Lower(Dictionary<int, int> held, int list, int at)
        {
            if (!(held.TryGetValue(list, out var first) && first < at))
            {
                held[list] = at;
            }
        }
    }

    /// <summary>
    /// The patterns on the way down the tree from the root to where the walk stands, kept by list, so a pattern is passed only
    /// the lists it is weighed against: none of its own list's is ever passed. A pattern that names a path written out
    /// (<see cref="GlobPattern.NamesAPath"/>) is passed only the patterns of other lists that name none, and only the lists
    /// holding such - two written out are settled by list as the walk goes up (<see cref="FirstOf"/>) - and one that names
    /// none every pattern of every other list on the way.
    /// </summary>
    private sealed class Way
    {
        /// <summary>Each list's patterns on the way; empty for a list with none there now.</summary>
        private readonly Dictionary<int, OnTheWay> _byList = [];

        /// <summary>The lists with a pattern on the way, in the order each came onto it.</summary>
        private readonly List<int> _lists = [];

        /// <summary>The lists with a pattern that names no path written out on the way, in the order each such came onto it.</summary>
        private readonly List<int> _unwritten = [];

        /// <summary>Puts <paramref name="entry"/> on the way, last of its list's.</summary>
        public void Add((int List, int At, GlobPattern Pattern) entry)
        {
            if (!_byList.TryGetValue(entry.List, out var of))
            {
                _byList[entry.List] = of = new OnTheWay();
            }

            if (of.Count == 0)
            {
                _lists.Add(entry.List);
            }

            if (!entry.Pattern.NamesAPath && of.Others.Count == 0)
            {
                _unwritten.Add(entry.List);
            }

            of.Add(entry);
        }

        /// <summary>
        /// Takes off the way the patterns of a node the walk leaves, last first: the last its lists took on, so a list left
        /// with none, or with none that names no path written out, goes from the end of <see cref="_lists"/> or of
        /// <see cref="_unwritten"/>.
        /// </summary>
        public void Leave(List<(int List, int At, GlobPattern Pattern)> here)
        {
            for (var at = here.Count - 1; at >= 0; at--)
            {
                var of = _byList[here[at].List];
                of.RemoveLast(here[at]);

                if (!here[at].Pattern.NamesAPath && of.Others.Count == 0)
                {
                    _unwritten.RemoveAt(_unwritten.Count - 1);
                }

                if (of.Count == 0)
                {
                    _lists.RemoveAt(_lists.Count - 1);
                }
            }
        }

        /// <summary>
        /// The patterns on the way <paramref name="deep"/> is weighed against: those of the list weighed against alone, where
        /// one is and it is another; those of every other list otherwise - never its own list's. A pattern that names a path
        /// written out is passed only those that name none, of the lists holding such; one that names none, every pattern
        /// the lists hold. Each list passed and each pattern given is a counted step.
        /// </summary>
        /// <param name="deep">The pattern weighed, with its list's place.</param>
        /// <param name="against">The place of the one list every other is weighed against alone; null where every two are.</param>
        public IEnumerable<(int List, int At, GlobPattern Pattern)> WeighedWith((int List, int At, GlobPattern Pattern) deep, int? against)
        {
            var written = deep.Pattern.NamesAPath;

            foreach (var other in against is { } one && one != deep.List ? [one] : written ? _unwritten : _lists)
            {
                Work.Step();

                if (other == deep.List || !_byList.TryGetValue(other, out var of))
                {
                    continue;
                }

                foreach (var entry in written ? of.Others : of.Written.Concat(of.Others))
                {
                    Work.Step();
                    yield return entry;
                }
            }
        }
    }

    /// <summary>One list's patterns on the way, in the order they came onto it: those that name a path written out apart from the rest.</summary>
    private sealed class OnTheWay
    {
        /// <summary>The patterns that name a path written out (<see cref="GlobPattern.NamesAPath"/>).</summary>
        public List<(int List, int At, GlobPattern Pattern)> Written { get; } = [];

        /// <summary>The patterns that name no path written out: holding a wildcard anywhere but a last <c>**</c>, or not anchored.</summary>
        public List<(int List, int At, GlobPattern Pattern)> Others { get; } = [];

        /// <summary>How many patterns of the list are on the way.</summary>
        public int Count => Written.Count + Others.Count;

        /// <summary>Puts <paramref name="entry"/> on, last of its kind.</summary>
        public void Add((int List, int At, GlobPattern Pattern) entry) => (entry.Pattern.NamesAPath ? Written : Others).Add(entry);

        /// <summary>Takes <paramref name="entry"/> off, the last of its kind put on.</summary>
        public void RemoveLast((int List, int At, GlobPattern Pattern) entry)
        {
            var of = entry.Pattern.NamesAPath ? Written : Others;
            of.RemoveAt(of.Count - 1);
        }
    }

    /// <summary>A node of the tree of names: the patterns whose leading names end here, and the names below it.</summary>
    /// <param name="names">How names are compared.</param>
    private sealed class Node(IEqualityComparer<string> names)
    {
        /// <summary>The patterns whose leading names end at this node.</summary>
        public List<(int List, int At, GlobPattern Pattern)> Here { get; } = [];

        /// <summary>The nodes one name below, by their name.</summary>
        public Dictionary<string, Node> Children { get; } = new(names);

        /// <summary>
        /// Once the walk has left the node, until the node above takes it: of each list naming a path written out at the node or
        /// beneath it, the first such in the order written.
        /// </summary>
        public Dictionary<int, int>? Beneath { get; set; }

        /// <summary>The node <paramref name="name"/> below this one, made where it is not yet.</summary>
        public Node Below(string name)
        {
            if (!Children.TryGetValue(name, out var below))
            {
                Children[name] = below = new Node(names);
            }

            return below;
        }
    }
}
