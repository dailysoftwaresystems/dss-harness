using System.Runtime.InteropServices;
using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The key a check that refuses compares names by (<see cref="PathCase.Refusing"/>): two names any file system takes for one
/// have one key, so a refusal keyed by it misses no spelling of what it refuses. Unicode's compatibility caseless match
/// (its definition D146: a name decomposed canonically, folded in full, decomposed for compatibility, folded and decomposed
/// again), every default-ignorable code point left out at each step, and coarser than Unicode's own folding where a file
/// system's is, or where file systems taken together are:
/// <list type="bullet">
/// <item>a dotless i is an i, as an ignore-case comparison of upper cases - Windows', and the runtime's - takes ı for I;</item>
/// <item>the three Georgian scripts are one, as a table of an older Unicode's lower cases takes them - Unicode 2.1 lower-cased
/// Asomtavruli to Mkhedruli, where Unicode now folds it to Nuskhuri - so a Nuskhuri letter is the Mkhedruli one, and with it
/// the Asomtavruli letter that folds to it;</item>
/// <item>an iota stands among the marks beside it as the iota subscript stands - after them, its canonical class the
/// highest of all - for that subscript is upper-cased to an iota where it stands by a system that normalizes nothing -
/// Windows' - and moved past the marks before it by one that normalizes - macOS's - so the two take an iota on either side
/// of a mark for one name.</item>
/// </list>
/// So macOS's names (either normalization, what HFS+ ignores left out), Linux's folded directories (decomposed and folded
/// in full) and Windows' (each unit upper-cased) are each told by one key. The data is the Unicode Character Database's
/// <see cref="Version"/> - each character's canonical class, its canonical decomposition, what folding it in full and
/// decomposing that for compatibility makes of it, and the default-ignorable code points - embedded as one table
/// (<c>FileSystem/unicode-folding.bin</c>, made from the database's files by <c>.github/scripts/unicode-folding.cs</c>) and
/// read once a process: no machine's ICU is read - the tool runs under invariant globalization, where the runtime normalizes
/// nothing - so a name has the same key on every machine. A Hangul syllable is decomposed by Unicode's arithmetic, never
/// held. A key is made in work linear in the name: each code point decomposed and mapped a bounded number of times, each run
/// of marks put in order by a counting sort of their classes; a name of ASCII alone is its lower case, made in one pass.
/// </summary>
internal static class UnicodeFolding
{
    /// <summary>The table's name among the core's embedded resources (<c>DssHarness.Core.csproj</c>).</summary>
    private const string Resource = "DssHarness.Core.UnicodeFolding";

    /// <summary>What the table is, as what is said where it does not read back names it (<see cref="UnicodeTableReading"/>).</summary>
    private const string Named = "the table of how Unicode's characters fold";

    /// <summary>The first Hangul syllable, whose decomposition the others' are counted from.</summary>
    private const int SyllableBase = 0xAC00;

    /// <summary>The first leading consonant jamo: a syllable begins with one of 19.</summary>
    private const int LeadingBase = 0x1100;

    /// <summary>The first vowel jamo: a syllable holds one of 21 after its leading consonant.</summary>
    private const int VowelBase = 0x1161;

    /// <summary>The jamo before the first trailing consonant: a syllable ends with one of 27, or with none, counted as this one.</summary>
    private const int TrailingBase = 0x11A7;

    /// <summary>How many vowels a syllable may hold.</summary>
    private const int VowelCount = 21;

    /// <summary>How many trailing consonants a syllable may end with, none among them.</summary>
    private const int TrailingCount = 28;

    /// <summary>How many syllables begin with each leading consonant.</summary>
    private const int PerLeading = VowelCount * TrailingCount;

    /// <summary>How many syllables there are.</summary>
    private const int SyllableCount = 19 * PerLeading;

    /// <summary>The dotless i, taken for an i.</summary>
    private const int DotlessI = 0x0131;

    /// <summary>The iota every form of the iota subscript folds to, ordered among the marks as the subscript is.</summary>
    private const int Iota = 0x03B9;

    /// <summary>The iota subscript, whose class the iota is ordered by.</summary>
    private const int Subscript = 0x0345;

    /// <summary>The first Mkhedruli letter: the first Nuskhuri letter is taken for it, and each next one for the next.</summary>
    private const int Mkhedruli = 0x10D0;

    /// <summary>The first Nuskhuri letter, which the first Asomtavruli letter folds to.</summary>
    private const int Nuskhuri = 0x2D00;

    /// <summary>
    /// How many Nuskhuri letters are taken for a Mkhedruli one: the 38 that the Asomtavruli letters Unicode 2.1 lower-cased to
    /// Mkhedruli - U+10A0 to U+10C5 - fold to; an Asomtavruli letter Unicode gave later has no Mkhedruli letter it was taken for.
    /// </summary>
    private const int GeorgianPairs = 38;

    /// <summary>The fullwidth solidus: a <c>/</c> a mapping makes, as the key takes it (<see cref="Key"/>).</summary>
    private const int FullwidthSolidus = 0xFF0F;

    /// <summary>The fullwidth reverse solidus: a <c>\</c> a mapping makes, as the key takes it (<see cref="Key"/>).</summary>
    private const int FullwidthReverseSolidus = 0xFF3C;

    private static Table? _table;

    /// <summary>The table, read once a process - its reading, and the weighing of its widest key, no step of the call that
    /// first needs it (<see cref="Work.Uncounted{T}(Func{T})"/>).</summary>
    private static Table Built => LazyInitializer.EnsureInitialized(ref _table, () => Work.Uncounted(Read));

    /// <summary>The version of the Unicode Character Database the table is of, as it says of itself.</summary>
    public static string Version => Built.Version;

    /// <summary>How many code points the table holds a canonical class of: those whose class is not 0.</summary>
    public static int ClassCount => Built.ClassCount;

    /// <summary>How many code points the table holds a canonical decomposition of, a Hangul syllable's never among them.</summary>
    public static int CanonicalCount => Built.CanonicalCount;

    /// <summary>How many code points with no canonical decomposition the table holds what folding and decomposing makes of.</summary>
    public static int MappedCount => Built.MappedCount;

    /// <summary>How many code points are default-ignorable, as the table says.</summary>
    public static int IgnorableCount => Built.IgnorableCount;

    /// <summary>
    /// The most units of text the key of one character of a name may be: what its compatibility decomposition makes of the
    /// longest - <c>U+FDFA</c>, eighteen - as the table says; a character the table maps nothing of keys as itself, or as the
    /// three jamo of a Hangul syllable. What a pattern's wildcard for one character matches over the key
    /// (<see cref="KeyedSegment"/>): nothing, for a default-ignorable one, up to this many.
    /// </summary>
    public static int Widest => Built.Widest;

    /// <summary>
    /// <paramref name="text"/> decomposed canonically by the table, each accent a character of its own after its letter, the
    /// default-ignorable characters left out: the same on every machine, where <see cref="string.Normalize(NormalizationForm)"/>
    /// under invariant globalization decomposes on some systems and not on others.
    /// </summary>
    /// <param name="text">The text.</param>
    public static string Decomposed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (Ascii.IsValid(text))
        {
            return text;
        }

        var into = new StringBuilder(text.Length);

        foreach (var point in Built.Decoded(text))
        {
            // Half of a surrogate pair standing alone is one unit, as it was read.
            _ = point >= 0x10000 ? into.Append(char.ConvertFromUtf32(point)) : into.Append((char)point);
        }

        return into.ToString();
    }

    /// <summary>
    /// The key of <paramref name="name"/>: alike for two names any file system takes for one (<see cref="UnicodeFolding"/>).
    /// Half of a surrogate pair standing alone is kept as itself.
    /// </summary>
    /// <param name="name">A name, or a path: each separator is kept, and no character that is none is keyed as one - a
    /// compatibility form of a separator (<c>U+FF0F</c>, or the <c>a/c</c> of <c>U+2100</c>) keyed as the fullwidth form,
    /// which a name may hold and no file system takes for a separator - so the key of a path is the keys of its names
    /// joined by its own separators.</param>
    public static string Key(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (Ascii.IsValid(name))
        {
            return string.Create(name.Length, name, static (into, from) =>
            {
                for (var at = 0; at < from.Length; at++)
                {
                    Work.Step();
                    into[at] = from[at] is >= 'A' and <= 'Z' ? (char)(from[at] | 0x20) : from[at];
                }
            });
        }

        var table = Built;
        var points = table.Folded(table.Decoded(name));
        var key = new StringBuilder(points.Count);

        foreach (var point in points)
        {
            Work.Step();

            if (point >= 0x10000)
            {
                key.Append((char)(0xD800 + ((point - 0x10000) >> 10))).Append((char)(0xDC00 + ((point - 0x10000) & 0x3FF)));
            }
            else
            {
                key.Append((char)point);
            }
        }

        return key.ToString();
    }

    /// <summary>
    /// Whether <paramref name="text"/> - a run of a pattern's literal text - keys alone as it keys among any text beside it,
    /// at its start (<c>Opens</c>) and at its end (<c>Closes</c>): so where the text a wildcard matches stands beside it, the
    /// key of the name is the key of that text beside the key of this. It does where the code point at that end is, at each
    /// step of the key that puts marks in order (<see cref="Key"/>), one of class 0 - nothing the step moves past it - and
    /// is no half of a surrogate pair standing alone, which a half beside it would make one character with. Text all of
    /// whose code points are default-ignorable keys as nothing, and does at both.
    /// </summary>
    /// <param name="text">The text.</param>
    public static (bool Opens, bool Closes) Bounded(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (Ascii.IsValid(text))
        {
            return (true, true);
        }

        var table = Built;
        var opens = !char.IsLowSurrogate(text[0]);
        var closes = !char.IsHighSurrogate(text[^1]);
        _ = table.Folded(table.Decoded(text), Weigh);

        return (opens, closes);

        // A step's order moves nothing past a code point of class 0, and leaves a run of others a run of others: so the ends
        // of what a step leaves are weighed as well as the ends of what it was given (Table.Folded).
        void Weigh(List<int> made, bool iotaAsSubscript)
        {
            if (made.Count > 0)
            {
                opens &= table.ClassOf(made[0], iotaAsSubscript) == 0;
                closes &= table.ClassOf(made[^1], iotaAsSubscript) == 0;
            }
        }
    }

    /// <summary>
    /// <paramref name="point"/> as the key takes each code point it maps or keeps: a dotless i an i, a Nuskhuri letter - one an
    /// Asomtavruli letter folds to among them - the Mkhedruli one (<see cref="UnicodeFolding"/>). None of these is mapped,
    /// nor any it is taken for, so taking one before it would be mapped and after are one.
    /// </summary>
    private static int Legacy(int point)
        => point == DotlessI ? 'i'
            : point is >= Nuskhuri and < Nuskhuri + GeorgianPairs ? point - Nuskhuri + Mkhedruli
            : point;

    /// <summary>
    /// The embedded table, read: a table that is not the generator's throws, since the build embeds it and no file of a
    /// repository writes it.
    /// </summary>
    private static Table Read()
    {
        var reading = UnicodeTableReading.Embedded(Resource, Named);

        if (!reading.Is("DSUF"u8) || reading.Byte() != 1)
        {
            throw reading.Malformed("its magic or its format byte is not the generator's");
        }

        var version = reading.Text();

        // The classes by code point, each the difference from the one before, then its class; each block of 256 code
        // points that holds one a block of its own.
        var classes = new byte[(Table.Last >> 8) + 1][];
        var classCount = reading.Count(eachAtLeast: 2);
        var point = 0;

        for (var at = 0; at < classCount; at++)
        {
            point = reading.After(point, first: at == 0, "a class");
            (classes[point >> 8] ??= new byte[256])[point & 0xFF] = reading.Byte();
        }

        var canonical = Mappings(ref reading);
        var mapped = Mappings(ref reading);

        // The ignorable ranges, in order: each its first's distance from the end of the one before, then its length less one.
        var ignorable = new (int First, int Last)[reading.Count(eachAtLeast: 2)];
        var end = 0;

        for (var at = 0; at < ignorable.Length; at++)
        {
            ignorable[at] = reading.Range(end, "an ignorable range");
            end = ignorable[at].Last + 1;
        }

        if (!reading.Ended)
        {
            throw reading.Malformed("bytes stand past its last range");
        }

        var table = new Table(version, classes, classCount, canonical, mapped, ignorable);
        _ = table.Widest;

        return table;
    }

    /// <summary>
    /// The next mappings of the table: by code point, each the difference from the one before - none written twice, none
    /// past the last - then how many code points it maps to, and each, none past the last.
    /// </summary>
    private static Dictionary<int, int[]> Mappings(ref UnicodeTableReading reading)
    {
        var count = reading.Count(eachAtLeast: 3);
        var mappings = new Dictionary<int, int[]>(count);
        var point = 0;

        for (var at = 0; at < count; at++)
        {
            point = reading.After(point, first: at == 0, "a mapping");
            var to = new int[reading.Count(eachAtLeast: 1)];

            if (to.Length == 0)
            {
                throw reading.Malformed($"{point:X} is mapped to nothing");
            }

            for (var part = 0; part < to.Length; part++)
            {
                to[part] = reading.CodePoint($"{point:X} is mapped to");
            }

            mappings.Add(point, to);
        }

        return mappings;
    }

    /// <summary>
    /// The table the generator wrote: each code point's canonical class, by blocks of 256; the canonical decompositions, each
    /// whole; what folding a code point with none in full and decomposing that for compatibility makes of it, where that is not
    /// itself; and the default-ignorable code points, as ranges in order.
    /// </summary>
    private sealed class Table(string version, byte[][] classes, int classCount, Dictionary<int, int[]> canonical, Dictionary<int, int[]> mapped, (int First, int Last)[] ignorable)
    {
        /// <summary>The last code point.</summary>
        public const int Last = UnicodeTableReading.LastCodePoint;

        public string Version => version;

        public int ClassCount => classCount;

        public int CanonicalCount => canonical.Count;

        public int MappedCount => mapped.Count;

        public int IgnorableCount => ignorable.Sum(range => range.Last - range.First + 1);

        /// <summary><see cref="UnicodeFolding.Widest"/>, weighed once; -1 before it is.</summary>
        private int _widest = -1;

        /// <summary>
        /// The most units of text the key of one code point is (<see cref="UnicodeFolding.Widest"/>): of each the table
        /// decomposes or maps, keyed; three, a Hangul syllable's jamo, at the least, for every other keys as itself.
        /// </summary>
        public int Widest
        {
            get
            {
                if (_widest < 0)
                {
                    var widest = 3;

                    foreach (var point in canonical.Keys.Concat(mapped.Keys))
                    {
                        var points = new List<int>();
                        Decomposed(point, points);
                        points = Folded(points);
                        widest = Math.Max(widest, points.Sum(each => each >= 0x10000 ? 2 : 1));
                    }

                    _widest = widest;
                }

                return _widest;
            }
        }

        /// <summary>
        /// The key's steps (<see cref="UnicodeFolding.Key"/>) over <paramref name="points"/>, decomposed canonically - the one
        /// place they are written, so what <see cref="UnicodeFolding.Bounded"/> weighs and <see cref="Widest"/> measures is
        /// the key the key makes: put in canonical order, an iota as itself; mapped (<see cref="Mapped"/>), and mapped again,
        /// for what a mapping makes may itself be mapped; put in canonical order again, an iota as the subscript. Where
        /// <paramref name="seen"/> is given, it is shown what each step is given at the first and what each leaves after, and
        /// whether an iota is taken for the subscript there.
        /// </summary>
        /// <param name="points">The code points, decomposed canonically; put in order in place.</param>
        /// <param name="seen">Shown the code points at each step, where given.</param>
        public List<int> Folded(List<int> points, Action<List<int>, bool>? seen = null)
        {
            seen?.Invoke(points, false);
            Order(points, iotaAsSubscript: false);
            points = Mapped(points);
            seen?.Invoke(points, false);
            points = Mapped(points);
            seen?.Invoke(points, false);
            Order(points, iotaAsSubscript: true);
            seen?.Invoke(points, true);

            return points;
        }

        /// <summary>
        /// <paramref name="name"/>'s code points, a surrogate pair read as one and a half standing alone as itself, each
        /// decomposed canonically (<see cref="Decomposed(int, List{int})"/>).
        /// </summary>
        public List<int> Decoded(string name)
        {
            var points = new List<int>(name.Length);

            for (var at = 0; at < name.Length; at++)
            {
                Work.Step();
                int point = name[at];

                if (char.IsHighSurrogate(name[at]) && at + 1 < name.Length && char.IsLowSurrogate(name[at + 1]))
                {
                    point = char.ConvertToUtf32(name[at], name[at + 1]);
                    at++;
                }

                Decomposed(point, points);
            }

            return points;
        }

        /// <summary>
        /// <paramref name="point"/>'s canonical class, or, where <paramref name="iotaAsSubscript"/>, an iota's as the
        /// subscript's: 0 for a code point the table holds none of, and for half of a surrogate pair standing alone.
        /// </summary>
        public int ClassOf(int point, bool iotaAsSubscript)
            => iotaAsSubscript && point == Iota ? ClassOf(Subscript, iotaAsSubscript: false)
                : point is >= 0 and <= Last && classes[point >> 8] is { } block ? block[point & 0xFF] : 0;

        /// <summary>Whether <paramref name="point"/> is default-ignorable: a search of the ranges, as many steps as their count has bits.</summary>
        private bool IsIgnorable(int point)
        {
            var (low, high) = (0, ignorable.Length - 1);

            while (low <= high)
            {
                var middle = (low + high) >>> 1;

                if (point < ignorable[middle].First)
                {
                    high = middle - 1;
                }
                else if (point > ignorable[middle].Last)
                {
                    low = middle + 1;
                }
                else
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// <paramref name="point"/> decomposed canonically onto <paramref name="into"/>: a Hangul syllable by Unicode's
        /// arithmetic, any other as the table holds it, or as itself; nothing of it that is default-ignorable.
        /// </summary>
        public void Decomposed(int point, List<int> into)
        {
            if (IsIgnorable(point))
            {
                return;
            }

            if (point - SyllableBase is var syllable && syllable is >= 0 and < SyllableCount)
            {
                into.Add(LeadingBase + (syllable / PerLeading));
                into.Add(VowelBase + (syllable % PerLeading / TrailingCount));

                if (syllable % TrailingCount != 0)
                {
                    into.Add(TrailingBase + (syllable % TrailingCount));
                }

                return;
            }

            if (!canonical.TryGetValue(point, out var parts))
            {
                into.Add(point);
                return;
            }

            foreach (var part in parts)
            {
                if (!IsIgnorable(part))
                {
                    into.Add(part);
                }
            }
        }

        /// <summary>
        /// <paramref name="points"/>, decomposed canonically and in order, folded in full and decomposed for compatibility: each
        /// mapped as the table holds it, or kept as itself, each code point so made taken as the key takes it (<see cref="Legacy"/>)
        /// and left out where default-ignorable - a separator a mapping makes taken as its fullwidth form, so no character
        /// that is none keys as one (<see cref="Key"/>); then put in canonical order.
        /// </summary>
        public List<int> Mapped(List<int> points)
        {
            var into = new List<int>(points.Count);

            foreach (var point in points)
            {
                Work.Step();

                if (!mapped.TryGetValue(point, out var parts))
                {
                    Add(into, point);
                    continue;
                }

                foreach (var part in parts)
                {
                    Add(into, part switch { '/' => FullwidthSolidus, '\\' => FullwidthReverseSolidus, _ => part });
                }
            }

            Order(into, iotaAsSubscript: false);
            return into;
        }

        /// <summary><paramref name="point"/>, taken as the key takes it (<see cref="Legacy"/>), added to <paramref name="into"/> unless it is default-ignorable.</summary>
        private void Add(List<int> into, int point)
        {
            var taken = Legacy(point);

            if (!IsIgnorable(taken))
            {
                into.Add(taken);
            }
        }

        /// <summary>
        /// <paramref name="points"/> put in canonical order: each run of code points whose class is not 0 sorted by class,
        /// those of one class kept in the order they stand - an iota's taken for the subscript's where
        /// <paramref name="iotaAsSubscript"/>. A run already in order is left as it is; another is sorted by counting its
        /// classes, in steps linear in it.
        /// </summary>
        public void Order(List<int> points, bool iotaAsSubscript)
        {
            var span = CollectionsMarshal.AsSpan(points);

            for (var at = 0; at < span.Length;)
            {
                if (ClassOf(span[at], iotaAsSubscript) == 0)
                {
                    at++;
                    continue;
                }

                var start = at;
                var sorted = true;

                for (var last = 0; at < span.Length; at++)
                {
                    var now = ClassOf(span[at], iotaAsSubscript);

                    if (now == 0)
                    {
                        break;
                    }

                    Work.Step();
                    sorted &= now >= last;
                    last = now;
                }

                if (!sorted)
                {
                    Sorted(span[start..at], iotaAsSubscript);
                }
            }
        }

        /// <summary><paramref name="run"/> sorted by class, those of one class kept in the order they stand: a counting sort.</summary>
        private void Sorted(Span<int> run, bool iotaAsSubscript)
        {
            Span<int> starts = stackalloc int[257];
            starts.Clear();

            foreach (var point in run)
            {
                starts[ClassOf(point, iotaAsSubscript) + 1]++;
            }

            for (var at = 1; at < starts.Length; at++)
            {
                starts[at] += starts[at - 1];
            }

            var placed = new int[run.Length];

            foreach (var point in run)
            {
                placed[starts[ClassOf(point, iotaAsSubscript)]++] = point;
            }

            placed.CopyTo(run);
        }
    }
}
