namespace DssHarness.Core.FileSystem;

/// <summary>A directory or a file with the short 8.3 name Windows keeps for it beside its long one.</summary>
/// <param name="Path">Its path, whole, by its long name.</param>
/// <param name="Short">Its short name, in the directory that holds it.</param>
public sealed record ShortenedName(string Path, string Short);

/// <summary>
/// Places a path is weighed against as a check that refuses weighs it: each by its key, so it is found by every spelling of
/// it any file system takes - in any letter case or Unicode form (<see cref="PathCase.Refusing"/>) - and, from the root
/// <c>/</c>, by both names macOS gives what is on its data volume, with that volume's name and without it, at every depth:
/// a path is in a place where either name of it is in either name of the place, so whichever name the system gives a path,
/// a place holds it. Held as a tree of their names' keys (<see cref="KeyedPlaces{T}"/>). The one owner of which of them a
/// path is in: a path given whole (<see cref="Holding"/>), or each place a walk reaches, a name at a time from where the
/// place above it stands (<see cref="Walk"/>) - both stood a name at a time by the one reading of the data volume's names
/// (<see cref="Stood.Then"/>), in steps linear in the path however many places there are, however deep, and however many
/// places the walk tells on the way. An isolation's hidden places are weighed so, the places the work of the live launches
/// writes, and the places no file tool of an agent reaches.
/// </summary>
internal sealed class RefusingPlaces
{
    /// <summary>What macOS names its data volume by: what is in it is named without it too, as a home directory is.</summary>
    private const string DataVolume = "/System/Volumes/Data";

    /// <summary>The data volume's name keyed as every path is compared here (<see cref="PathCase.Refusing"/>).</summary>
    private static readonly RefusingKey DataVolumeKey = KeyedDataVolume();

    /// <summary>The keys of the data volume's names, in order (<see cref="DataVolume"/>).</summary>
    private static readonly string[] DataVolumeNames = DataVolumeKey.Text.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Each place by its key (<see cref="Kept"/>), with what is told of it.</summary>
    private readonly KeyedPlaces<string> _places;

    /// <summary>
    /// Where a path from the root <c>/</c> begins in the places' tree: in the innermost place at or above the data volume's
    /// name - <c>/System/Volumes/Data</c>, <c>/System/Volumes</c>, <c>/System</c> or the root - as every such path is named
    /// below the volume's name too, by its other name; in none where none is.
    /// </summary>
    private readonly KeyedPlaces<string>.Trail _fromRoot;

    /// <summary>Whether any place is from the root <c>/</c>: each is below the data volume's name by its other name.</summary>
    private readonly bool _fromSlash;

    /// <summary>Holds <paramref name="places"/>: for a place given more than once, what is told of it first.</summary>
    /// <param name="places">Each place's path - whole, or read from where this process works - and what is told of it.</param>
    /// <param name="shortened">
    /// Directories on the way to them with the short name each has beside its long one: a path is in a place by either name
    /// of each, in any mixture, and never for being in such a directory.
    /// </param>
    public RefusingPlaces(IEnumerable<KeyValuePair<string, string>> places, IEnumerable<ShortenedName>? shortened = null)
    {
        ArgumentNullException.ThrowIfNull(places);

        var keyed = places.Select(place => KeyValuePair.Create(Kept(place.Key), place.Value)).ToList();

        _places = new KeyedPlaces<string>(keyed, (shortened ?? []).Select(one => (Kept(one.Path), PathCase.Refusing(one.Short).Text)));
        _fromSlash = keyed.Exists(place => place.Key.Text.StartsWith('/'));
        _fromRoot = _places.StartIn(_places.Holding(DataVolumeKey));
    }

    /// <summary>
    /// The data volume's name keyed (<see cref="DataVolumeKey"/>): made once a process, and so no step of the call that first
    /// weighs a path here (<see cref="Work.Uncounted{T}(Func{T})"/>).
    /// </summary>
    internal static RefusingKey KeyedDataVolume() => Work.Uncounted(() => PathCase.Refusing(DataVolume));

    /// <summary>Whether no place is held.</summary>
    public bool IsEmpty => _places.IsEmpty;

    /// <summary>Holds <paramref name="places"/>, each told by itself: the places of a list that stand for themselves alone.</summary>
    /// <param name="places">Each place's path, whole or read from where this process works.</param>
    public static RefusingPlaces Of(IEnumerable<string> places)
    {
        ArgumentNullException.ThrowIfNull(places);

        return new(places.Select(place => KeyValuePair.Create(place, place)));
    }

    /// <summary>
    /// What is told of the place <paramref name="path"/> lies in, or is - the innermost where one is in another; null where
    /// none: the path keyed once, and walked down the places' names along its own (<see cref="Stand"/>) - a key of a path is
    /// the keys of its names, joined - in steps linear in it however many places there are and however deep.
    /// </summary>
    /// <param name="path">A path, whole or read from where this process works.</param>
    public string? Holding(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return _places.IsEmpty ? null : Stand(path).Held;
    }

    /// <summary>
    /// Whether a place is below <paramref name="directory"/>, by either name of each (<see cref="Stood"/>): along its own
    /// names, and, where it is the data volume's name or above it - <c>/System/Volumes</c>, <c>/System</c>, the root - any
    /// place from the root <c>/</c>, which is below that name by its other name.
    /// </summary>
    /// <param name="directory">A directory, whole or read from where this process works.</param>
    public bool AnyBelow(string directory) => Stand(directory) is var stood && (stood.AnyBelow || (_fromSlash && stood.AboveTheVolume));

    /// <summary>Where each place one walk reaches stands among these, found a name at a time (<see cref="Walk"/>).</summary>
    public Walk Walked() => new(this);

    /// <summary>
    /// The names a check that refuses weighs the whole path <paramref name="whole"/> by, where it reads what lies beneath a
    /// place rather than which of a set holds it: the path itself first, and - from the root <c>/</c> - its other name by
    /// macOS's data volume, read as a walk reads the volume's names - each of the path's own names in turn
    /// (<see cref="KeyedPlaces{T}.Parts(string)"/>), keyed as a walk keys the name it reaches (<see cref="Walk.StoodAt"/>),
    /// and met as a walk meets it (<see cref="Met"/>): without the volume's
    /// name where it is the volume's name or on the volume by it - the volume's name itself the root - and with it where it
    /// is not, as every path from the root is named below that name too. So a path is beneath a place where either of its
    /// names is beneath the place's name, as <see cref="Holding"/> weighs it; the names after the volume's are the path's
    /// own, as spelt.
    /// </summary>
    /// <param name="whole">A path, whole.</param>
    internal static IEnumerable<string> Names(string whole)
    {
        ArgumentNullException.ThrowIfNull(whole);

        yield return whole;

        if (!whole.StartsWith('/'))
        {
            yield break;
        }

        var on = 0;

        foreach (var part in KeyedPlaces<string>.Parts(whole))
        {
            if ((on = Met(on, PathCase.Refusing(whole[part]).Text)) < 0)
            {
                break;
            }

            // On the volume by its name: the names after its last are the path's own, none after it the root.
            if (on == DataVolumeNames.Length)
            {
                var end = part.End.GetOffset(whole.Length);

                yield return end == whole.Length ? "/" : whole[end..];
                yield break;
            }
        }

        yield return whole.Length == 1 ? DataVolume : DataVolume + whole;
    }

    /// <summary>
    /// A place's path <paramref name="path"/> as it is kept: whole, keyed as a check that refuses compares
    /// (<see cref="PathCase.Refusing"/>), so a place is found by every spelling of it any file system takes - in any letter
    /// case or Unicode form - and, where it is on the data volume by that volume's name and a name below it
    /// (<see cref="VolumeNamesOf"/>), without that name, as every path is weighed there by the names after it
    /// (<see cref="Stood"/>). One at or above the volume's name is kept by that name, and holds every path from the root
    /// <c>/</c> (<see cref="_fromRoot"/>).
    /// </summary>
    private static RefusingKey Kept(string path)
    {
        var key = PathCase.Refusing(Whole(path));
        var (on, end) = VolumeNamesOf(key);

        return on == DataVolumeNames.Length && end < key.Text.Length ? key.After(end) : key;
    }

    /// <summary>
    /// How many of the data volume's names begin the path keyed <paramref name="key"/> from the root <c>/</c>, a name at a
    /// time as a walk meets them (<see cref="Met"/>) - all of them where it is the volume's name or on the volume by it,
    /// -1 where it is not on, at or above the volume's name - and where in the key the last of them met ends: how a place
    /// is kept (<see cref="Kept"/>).
    /// </summary>
    private static (int On, int End) VolumeNamesOf(RefusingKey key)
    {
        var on = key.Text.StartsWith('/') ? 0 : -1;
        var end = 0;

        foreach (var part in KeyedPlaces<string>.Parts(key))
        {
            if (on is < 0 || on >= DataVolumeNames.Length)
            {
                break;
            }

            on = Met(on, key.Text.AsSpan(part));
            end = part.End.GetOffset(key.Text.Length);
        }

        return (on, end);
    }

    /// <summary>
    /// How many of the data volume's names a path from the root <c>/</c> has met once the name keyed <paramref name="key"/>
    /// follows the <paramref name="on"/> it had met, fewer than all of them: one more where it is the volume's next name,
    /// and -1 otherwise, as ever after. Asked of no name once all are met - what follows is on the volume, which each caller
    /// tells itself. The one reading of the volume's names, for a path given whole, a place kept and a walk alike
    /// (<see cref="Stood.Then"/>, <see cref="Names"/>, <see cref="VolumeNamesOf"/>).
    /// </summary>
    private static int Met(int on, ReadOnlySpan<char> key)
        => on >= 0 && key.Equals(DataVolumeNames[on], StringComparison.Ordinal) ? on + 1 : -1;

    /// <summary><paramref name="path"/> whole, with no separator at its end.</summary>
    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Where the path <paramref name="path"/> stands, made whole and keyed as every path is compared here: each of its names
    /// in turn (<see cref="KeyedPlaces{T}.Parts(RefusingKey)"/>) taken a step down from the root, as each name a walk reaches is
    /// (<see cref="Stood.Then"/>) - the one reading of the data volume's names, for a path given whole and for a walk alike.
    /// </summary>
    private Stood Stand(string path)
    {
        var key = PathCase.Refusing(Whole(path));
        var stood = key.Text.StartsWith('/') ? new Stood(_fromRoot, default, 0) : new Stood(_places.Start, default, -1);

        foreach (var part in KeyedPlaces<string>.Parts(key))
        {
            stood = stood.Then(key.Text.AsSpan(part), _fromRoot);
        }

        return stood;
    }

    /// <summary>
    /// Where each place one walk reaches stands among the places: from the nearest place above it already found, a name at a
    /// time (<see cref="Stood.Then"/>) - or from what it is keyed as whole (<see cref="Stand"/>), where it begins or is a
    /// name below that, as what the system names whole may hold a name it shortens. Each place is found once and kept, so a
    /// walk of a path of n names takes a step a name however many of its places are asked about, in whatever order.
    /// </summary>
    /// <param name="places">The places.</param>
    internal sealed class Walk(RefusingPlaces places)
    {
        /// <summary>Where each place the walk reached stands, by the place itself.</summary>
        private readonly Dictionary<WalkedPath, Stood> _stood = [];

        /// <summary>What is told of the place <paramref name="place"/> is in, or is - the innermost; null where none.</summary>
        /// <param name="place">A place the walk reached.</param>
        public string? Holding(WalkedPath place) => StoodAt(place).Held;

        /// <summary>Whether a place is in <paramref name="directory"/> itself, by its last name.</summary>
        /// <param name="directory">A directory the walk reached.</param>
        public bool AnyIn(WalkedPath directory) => StoodAt(directory).AnyIn;

        /// <summary>
        /// Where <paramref name="named"/> stands: from the nearest place above it already found, a name at a time - or from
        /// what it is keyed as whole (<see cref="Stand"/>), where it begins or is a name below that.
        /// </summary>
        private Stood StoodAt(WalkedPath named)
        {
            ArgumentNullException.ThrowIfNull(named);

            var way = new Stack<WalkedPath>();
            var at = named;
            Stood stood;

            while (!_stood.TryGetValue(at, out stood))
            {
                if (at.Depth <= 1)
                {
                    _stood[at] = stood = places.Stand(at.Text);
                    break;
                }

                way.Push(at);
                at = at.Above!;
            }

            while (way.TryPop(out var below))
            {
                _stood[below] = stood = stood.Then(PathCase.Refusing(below.Name).Text, places._fromRoot);
            }

            return stood;
        }
    }

    /// <summary>
    /// Where a path stands among the places, by both names of what is on macOS's data volume: along its own names - from the
    /// root <c>/</c> begun in the innermost place at or above the volume's name, as every such path is named below that name
    /// too - and, once it is on the volume by that volume's whole name, along the names after it from the root, as what is
    /// on the volume is named without it too and is kept so (<see cref="Kept"/>).
    /// </summary>
    /// <param name="Trail">Where its names lead in the places' tree.</param>
    /// <param name="Below">Where the names after the data volume's lead from the root, once the volume's names have all been met.</param>
    /// <param name="On">How many of the data volume's names begin it, from the root <c>/</c>, all of them once it is on the volume; -1 where it is not on, at or above the volume's name.</param>
    private readonly record struct Stood(KeyedPlaces<string>.Trail Trail, KeyedPlaces<string>.Trail Below, int On)
    {
        /// <summary>Whether it is the data volume's name or on the volume by it: what is there stands by the names after it (<see cref="Below"/>).</summary>
        private bool OnTheVolume => On >= DataVolumeNames.Length;

        /// <summary>Whether it is above the data volume's name - the root, <c>/System</c>, <c>/System/Volumes</c> - by its own names.</summary>
        public bool AboveTheVolume => On >= 0 && On < DataVolumeNames.Length;

        /// <summary>The place it is in, the innermost; null where none.</summary>
        public string? Held => (OnTheVolume ? Below : Trail).Held;

        /// <summary>Whether a place is in it, by its last name.</summary>
        public bool AnyIn => (OnTheVolume ? Below : Trail).AnyIn;

        /// <summary>Whether a place is below it, by its own names, or the names after the data volume's where it is on it.</summary>
        public bool AnyBelow => (OnTheVolume ? Below : Trail).AnyBelow;

        /// <summary>
        /// Where the path one name further stands, the name keyed: once the data volume's names have all been met from the
        /// root, the names after them walked from the root too (<paramref name="fromRoot"/>), as every path on the volume is
        /// kept without them (<see cref="Kept"/>) - so a place found there is innermost, below any at or above the volume's
        /// name, which the walk from the root begins in.
        /// </summary>
        /// <param name="key">The next name, keyed.</param>
        /// <param name="fromRoot">Where a path from the root begins (<see cref="_fromRoot"/>).</param>
        public Stood Then(ReadOnlySpan<char> key, KeyedPlaces<string>.Trail fromRoot)
            => OnTheVolume ? new Stood(Trail.Then(key), Below.Then(key), On)
                : Met(On, key) is var on && on == DataVolumeNames.Length ? new Stood(Trail.Then(key), fromRoot, on)
                : new Stood(Trail.Then(key), default, on);
    }
}
