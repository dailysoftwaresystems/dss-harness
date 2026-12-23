using System.Globalization;
using DssHarness.Core.Build;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Which programs of a leg's build are made of which file, and which of several files that define one function each takes, as the
/// build says it (<see cref="StartedPrograms"/>): what <see cref="ProgramWays"/> tells the programs apart by.
/// </summary>
/// <remarks>
/// <para>
/// What a program takes is told by one plain rule: the definition of its own files, else that of the first library of its link that
/// holds one, what is behind a shared library after all the link names, nearest first. A linker reads archives in order, and a
/// shared library may hold a definition of its own, so what a library's own call comes to can be another: there the
/// program takes none that is told (<see cref="Unsure"/>). No linker is imitated past that rule.
/// </para>
/// <para>
/// The programs that link a library are told only of one that is asked of - a library what changed comes to -, by one walk of the
/// libraries and the programs that link it, however long a chain it is in. What files are held alike share one <see cref="Holder"/>,
/// so nothing is told again for each file of a library, nor of a precompiled header, nor for each name the same files define.
/// </para>
/// </remarks>
internal sealed class MadePrograms
{
    private readonly ProgramSets _of;
    private readonly Dictionary<StartedProgram, int> _orders = new(ReferenceEqualityComparer.Instance);
    private readonly List<StartedProgram> _programs = [];
    private readonly Dictionary<string, Direct> _direct;
    private readonly Dictionary<StartedReads, Direct> _parts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StartedLibrary, (int Order, List<int> Programs, List<StartedLibrary> By)> _linking = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(int Program, int Library), int> _linkAt = [];
    private readonly Dictionary<(int By, int Library), int> _linkIn = [];

    private readonly Dictionary<string, Holder> _holders;
    private readonly Dictionary<StartedReads, Holder> _partHolders = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _holderIds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ProgramSet> _ofHolder = [];
    private readonly Dictionary<StartedLibrary, Linkers> _linkers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, IReadOnlyDictionary<StartedLibrary, int>> _binaries = [];
    private readonly Dictionary<IReadOnlyList<string>, Taken> _takenBy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, Taken> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Taken, int Holder), ProgramSet> _unsure = [];
    private readonly Lazy<ProgramSet> _untold;

    /// <summary>Reads what <paramref name="started"/> says of the build.</summary>
    /// <param name="started">What the leg's build makes, and what its units start.</param>
    /// <param name="of">The sets of programs.</param>
    public MadePrograms(StartedPrograms started, ProgramSets of)
    {
        _of = of;
        _direct = new(started.Files);
        _holders = new(started.Files);
        _untold = new(Untold);

        foreach (var program in started.Made.Concat(started.Of.Values.SelectMany(each => each)).Where(program => program.Target is not null))
        {
            Work.Step();

            if (!_orders.TryAdd(program, _programs.Count))
            {
                continue;
            }

            foreach (var held in Holding(program.Sources, program.Included, program.Read, program.Through))
            {
                held.Programs.Add(_programs.Count);
            }

            _programs.Add(program);
        }

        foreach (var library in Walk.Visit([.. started.Libraries, .. _programs.SelectMany(program => program.Links)], one => (object)one, one => one.Links, comparer: ReferenceEqualityComparer.Instance))
        {
            _linking[library] = (_linking.Count, [], []);
        }

        for (var order = 0; order < _programs.Count; order++)
        {
            foreach (var library in _programs[order].Links)
            {
                Work.Step();

                if (_linkAt.TryAdd((order, _linking[library].Order), _linkAt.Count))
                {
                    _linking[library].Programs.Add(order);
                }
            }
        }

        foreach (var library in _linking.Keys)
        {
            foreach (var behind in library.Links)
            {
                Work.Step();

                if (_linkIn.TryAdd((_linking[library].Order, _linking[behind].Order), _linkIn.Count))
                {
                    _linking[behind].By.Add(library);
                }
            }

            foreach (var held in Holding(library.Sources, library.Included, library.Read, library.Through))
            {
                held.Libraries.Add(library);
            }

            foreach (var file in Work.Each(library.Sources))
            {
                DirectOf(file).SourceOf.Add(library);
            }
        }

        foreach (var part in _parts.Keys)
        {
            foreach (var file in Work.Each(part.Included.Concat(part.Read)))
            {
                DirectOf(file).Parts.Add(part);
            }
        }

        IEnumerable<Direct> Holding(IReadOnlyList<string> sources, IReadOnlyList<string> included, IReadOnlyList<string> read, IReadOnlyList<StartedReads> through)
        {
            foreach (var file in Work.Each(sources.Concat(included).Concat(read)))
            {
                yield return DirectOf(file);
            }

            foreach (var part in Work.Each(through))
            {
                if (!_parts.TryGetValue(part, out var held))
                {
                    _parts[part] = held = new Direct();
                }

                yield return held;
            }
        }

        Direct DirectOf(string file) => _direct.TryGetValue(file, out var held) ? held : _direct[file] = new Direct();
    }

    /// <summary>The programs, by their orders.</summary>
    public IReadOnlyList<StartedProgram> Programs => _programs;

    /// <summary>Every library of the build.</summary>
    public IEnumerable<StartedLibrary> Libraries => _linking.Keys;

    /// <summary>The order of <paramref name="program"/>.</summary>
    /// <param name="program">A program of the build.</param>
    public int OrderOf(StartedProgram program) => _orders[program];

    /// <summary>Whether <paramref name="library"/> is compiled from <paramref name="file"/>, and does not only read it.</summary>
    /// <param name="file">A file of the tree.</param>
    /// <param name="library">A library made of it.</param>
    public bool IsSourceOf(string file, StartedLibrary library) => _direct.GetValueOrDefault(file)?.SourceOf.Contains(library) == true;

    /// <summary>The parts <paramref name="file"/> is read in, each by more than one compile (<see cref="StartedReads"/>).</summary>
    /// <param name="file">A file of the tree.</param>
    public IReadOnlyList<StartedReads> PartsOf(string file) => _direct.GetValueOrDefault(file)?.Parts ?? [];

    /// <summary>What holds <paramref name="file"/>.</summary>
    /// <param name="file">A file of the tree.</param>
    public Holder HolderOf(string file)
    {
        if (_holders.TryGetValue(file, out var known))
        {
            return known;
        }

        var direct = _direct.GetValueOrDefault(file);

        if (direct is { Programs.Count: 0, Libraries.Count: 0, Parts: [var only] })
        {
            return _holders[file] = HolderOf(only);
        }

        var parts = (direct?.Parts ?? []).Select(HolderOf).ToList();
        IReadOnlyList<StartedLibrary> libraries = direct is { Libraries.Count: 0 } && parts is [var one] ? one.In
            : [.. Work.Each((direct?.Libraries ?? []).Concat(parts.SelectMany(part => part.In))).Distinct<StartedLibrary>(ReferenceEqualityComparer.Instance)];

        return _holders[file] = Held(_of.Joined([_of.Of(direct?.Programs ?? []), .. parts.Select(part => part.Own)]), libraries);
    }

    /// <summary>What holds the files of <paramref name="part"/>.</summary>
    /// <param name="part">A part of what compiles read.</param>
    public Holder HolderOf(StartedReads part)
        => _partHolders.TryGetValue(part, out var known) ? known : _partHolders[part] = Held(_of.Of(_parts[part].Programs), _parts[part].Libraries);

    private Holder Held(ProgramSet own, IReadOnlyList<StartedLibrary> libraries)
    {
        var key = $"{own.Id}:{string.Join(',', libraries.Select(library => _linking[library].Order))}";

        if (!_holderIds.TryGetValue(key, out var id))
        {
            _holderIds[key] = id = _holderIds.Count;
        }

        return new Holder(id, own, libraries);
    }

    /// <summary>
    /// The programs made of what <paramref name="holder"/> holds; of a file that nothing says is held, those one of whose compiles, or
    /// of whose libraries', does not say what it read: such a file may be of those, and is of no other.
    /// </summary>
    /// <param name="holder">What holds a file.</param>
    public ProgramSet MadeOf(Holder holder)
        => _ofHolder.TryGetValue(holder.Id, out var known) ? known
            : _ofHolder[holder.Id] = holder.IsNone ? _untold.Value : _of.Joined([holder.Own, .. holder.In.Select(library => LinkersOf(library).Programs)]);

    /// <summary>What links <paramref name="library"/>, told by one walk of the libraries and the programs that do, once for the library.</summary>
    /// <param name="library">A library of the build.</param>
    public Linkers LinkersOf(StartedLibrary library)
        => _linkers.TryGetValue(library, out var known) ? known : _linkers[library] = Linking([library]);

    private Linkers Linking(IReadOnlyList<StartedLibrary> libraries)
    {
        var toward = new Dictionary<StartedLibrary, StartedLibrary?>(ReferenceEqualityComparer.Instance);
        var by = new Dictionary<int, StartedLibrary>();
        var open = new Queue<StartedLibrary>();

        foreach (var library in Work.Each(libraries))
        {
            if (toward.TryAdd(library, null))
            {
                open.Enqueue(library);
            }
        }

        while (open.TryDequeue(out var library))
        {
            foreach (var order in Work.Each(_linking[library].Programs))
            {
                by.TryAdd(order, library);
            }

            foreach (var linking in Work.Each(_linking[library].By))
            {
                if (toward.TryAdd(linking, library))
                {
                    open.Enqueue(linking);
                }
            }
        }

        return new Linkers(_of.Of(by.Keys), by, toward);
    }

    private ProgramSet Untold()
    {
        List<int> own = [.. Work.Each(Enumerable.Range(0, _programs.Count)).Where(order => _programs[order].Untold)];

        return own.Count == _programs.Count ? _of.Of(own) : _of.Joined([_of.Of(own), Linking([.. _linking.Keys.Where(library => library.Untold)]).Programs]);
    }

    /// <summary>
    /// The binaries besides a program's own that hold what <paramref name="holder"/> does: each shared or module library that is made of it,
    /// and each whose link names a static one that is, with where the last of those is in its link; -1 where it is made of it itself.
    /// </summary>
    /// <param name="holder">What holds a file.</param>
    public IReadOnlyDictionary<StartedLibrary, int> BinariesOf(Holder holder)
    {
        if (_binaries.TryGetValue(holder.Id, out var known))
        {
            return known;
        }

        var binaries = new Dictionary<StartedLibrary, int>(ReferenceEqualityComparer.Instance);

        foreach (var library in Work.Each(holder.In).Where(library => library.Kind != CMakeLibraryKind.Static))
        {
            binaries[library] = -1;
        }

        foreach (var library in holder.In.Where(library => library.Kind == CMakeLibraryKind.Static))
        {
            foreach (var by in Work.Each(_linking[library].By))
            {
                if (!binaries.TryGetValue(by, out var at) || (at >= 0 && at < LinkIn(by, library)))
                {
                    binaries[by] = LinkIn(by, library)!.Value;
                }
            }
        }

        return _binaries[holder.Id] = binaries;
    }

    private int? LinkIn(StartedLibrary by, StartedLibrary library) => _linkIn.TryGetValue((_linking[by].Order, _linking[library].Order), out var at) ? at : null;

    private int? LinkAt(int order, StartedLibrary library) => _linkAt.TryGetValue((order, _linking[library].Order), out var at) ? at : null;

    // ---- Which definition a program takes ----

    /// <summary>Of the programs made of <paramref name="file"/>, one of <paramref name="files"/> that each define one function, those that take its definition by the plain rule.</summary>
    /// <param name="files">The files that each define it.</param>
    /// <param name="file">One of them.</param>
    public ProgramSet Taking(IReadOnlyList<string> files, string file)
    {
        var taken = TakenOf(files);
        var holder = HolderOf(file);

        if (!taken.Of.TryGetValue(holder.Id, out var programs))
        {
            taken.Of[holder.Id] = programs = holder.IsNone
                ? _of.Of([.. Work.Each(MadeOf(holder).Orders).Where(order => !taken.Own.Contains(order) && !taken.First.ContainsKey(order))])
                : _of.Joined([holder.Own, .. Work.Each(holder.In).Select(library => _of.Of(taken.By.GetValueOrDefault(library) ?? []))]);
        }

        return programs;
    }

    /// <summary>
    /// The programs of which it is not told what a call in the file <paramref name="holder"/> holds comes to, of a function that each of
    /// <paramref name="files"/> defines: where the call is in a static library that the link names after the one the rule takes, and
    /// the program links another that defines it; and where it is in a shared library's binary, which holds or links a definition
    /// that is not the one the rule takes.
    /// </summary>
    /// <param name="files">The files that each define it.</param>
    /// <param name="holder">What holds the file the call is in.</param>
    public ProgramSet Unsure(IReadOnlyList<string> files, Holder holder)
    {
        var taken = TakenOf(files);

        if (_unsure.TryGetValue((taken.Id, holder.Id), out var known))
        {
            return known;
        }

        var unsure = new HashSet<int>();
        var libraries = holder.In.Where(library => library.Kind == CMakeLibraryKind.Static).ToHashSet<StartedLibrary>(ReferenceEqualityComparer.Instance);

        if (taken.Several.Count > 0 && libraries.Count > 0)
        {
            foreach (var order in taken.Several)
            {
                if (LinkAt(order, taken.First[order]) is { } first && Work.Each(_programs[order].Links).Any(library => libraries.Contains(library) && LinkAt(order, library) > first))
                {
                    unsure.Add(order);
                }
            }
        }

        var binaries = BinariesOf(holder);

        foreach (var library in Work.Each(binaries.Count < taken.Nearest.Count ? binaries.Keys : taken.Nearest.Keys))
        {
            if (!binaries.TryGetValue(library, out var calls) || !taken.Nearest.TryGetValue(library, out var nearest) || library.Kind != CMakeLibraryKind.Shared)
            {
                continue;
            }

            // The library's own link reads its archives in order too.
            var after = taken.Two.Contains(library) && calls >= 0 && calls > (LinkIn(library, nearest.Holder) ?? int.MaxValue);

            foreach (var order in Work.Each(LinkersOf(library).Programs.Orders))
            {
                if (after || !taken.First.TryGetValue(order, out var first) || !ReferenceEquals(first, nearest.Holder))
                {
                    unsure.Add(order);
                }
            }
        }

        return _unsure[(taken.Id, holder.Id)] = _of.Of([.. Work.Each(unsure).Where(order => !holder.Own.Holds(order))]);
    }

    /// <summary>
    /// What each program that holds a definition takes, told once for the files that are held alike: by one walk of the libraries and the
    /// programs that link one that holds it, each library told the nearest that does, itself first.
    /// </summary>
    private Taken TakenOf(IReadOnlyList<string> files)
    {
        if (_takenBy.TryGetValue(files, out var known))
        {
            return known;
        }

        List<Holder> holders = [.. Work.Each(files).Select(HolderOf).DistinctBy(holder => holder.Id).OrderBy(holder => holder.Id)];
        var key = string.Join(' ', holders.Select(holder => holder.Id.ToString(CultureInfo.InvariantCulture)));

        if (_taken.TryGetValue(key, out known))
        {
            return _takenBy[files] = known;
        }

        var own = holders.SelectMany(holder => Work.Each(holder.Own.Orders)).ToHashSet();
        var nearest = new Dictionary<StartedLibrary, (int Away, StartedLibrary Holder)>(ReferenceEqualityComparer.Instance);
        var level = Work.Each(holders.SelectMany(holder => holder.In)).Distinct<StartedLibrary>(ReferenceEqualityComparer.Instance).ToList();

        foreach (var library in level)
        {
            nearest[library] = (0, library);
        }

        for (var away = 1; level.Count > 0; away++)
        {
            var next = Work.Each(level.SelectMany(library => _linking[library].By)).Where(library => !nearest.ContainsKey(library)).Distinct<StartedLibrary>(ReferenceEqualityComparer.Instance).ToList();
            var found = next.Select(library => Work.Each(library.Links).Select(behind => nearest.GetValueOrDefault(behind)).First(behind => behind.Holder is not null && behind.Away == away - 1).Holder).ToList();

            for (var at = 0; at < next.Count; at++)
            {
                nearest[next[at]] = (away, found[at]);
            }

            level = next;
        }

        // Up to two that each library's binary and those behind it hold.
        var two = new Memo<StartedLibrary, (StartedLibrary? One, StartedLibrary? Other)>(
            library => library.Links.Where(nearest.ContainsKey),
            (library, behind) => Two([.. nearest[library].Away == 0 ? new StartedLibrary?[] { library } : [], .. behind.SelectMany(each => new[] { each.One, each.Other })]),
            library => (nearest[library].Holder, null),
            ReferenceEqualityComparer.Instance);
        var first = new Dictionary<int, (int Away, int At, StartedLibrary Holder)>();
        var met = new Dictionary<int, StartedLibrary>();
        var several = new HashSet<int>();

        foreach (var (library, (away, holder)) in nearest)
        {
            foreach (var order in Work.Each(_linking[library].Programs).Where(order => !own.Contains(order)))
            {
                var at = LinkAt(order, library)!.Value;

                if (!first.TryGetValue(order, out var before) || (away, at).CompareTo((before.Away, before.At)) < 0)
                {
                    first[order] = (away, at, holder);
                }

                var (one, other) = two.Of(library);

                if (other is not null || (met.TryGetValue(order, out var another) && !ReferenceEquals(another, one)))
                {
                    several.Add(order);
                }

                met[order] = one!;
            }
        }

        var by = new Dictionary<StartedLibrary, List<int>>(ReferenceEqualityComparer.Instance);

        foreach (var (order, (_, _, holder)) in first)
        {
            if (!by.TryGetValue(holder, out var orders))
            {
                by[holder] = orders = [];
            }

            orders.Add(order);
        }

        return _takenBy[files] = _taken[key] = new Taken(
            _taken.Count,
            own,
            first.ToDictionary(one => one.Key, one => one.Value.Holder),
            by,
            nearest,
            nearest.Keys.Where(library => two.Of(library).Other is not null).ToHashSet<StartedLibrary>(ReferenceEqualityComparer.Instance),
            several);

        static (StartedLibrary? One, StartedLibrary? Other) Two(IReadOnlyList<StartedLibrary?> each)
        {
            var one = Work.Each(each).FirstOrDefault(library => library is not null);

            return (one, Work.Each(each).FirstOrDefault(library => library is not null && !ReferenceEquals(library, one)));
        }
    }

    /// <summary>What holds a file, or a part that compiles share.</summary>
    /// <param name="Id">What two held by the same have alike, and no other.</param>
    /// <param name="Own">The programs made of it by a file of their own, or by what one of those reads.</param>
    /// <param name="In">The libraries made of it.</param>
    internal sealed record Holder(int Id, ProgramSet Own, IReadOnlyList<StartedLibrary> In)
    {
        /// <summary>Whether nothing says what holds it.</summary>
        public bool IsNone => Own.IsNone && In.Count == 0;
    }

    /// <summary>What links a library.</summary>
    /// <param name="Programs">The programs that do, by themselves or by a library between.</param>
    /// <param name="By">By each of those, which library of its link does, or is that one.</param>
    /// <param name="Toward">By each library that links it, the next on the way to it; null for itself.</param>
    internal sealed record Linkers(ProgramSet Programs, IReadOnlyDictionary<int, StartedLibrary> By, IReadOnlyDictionary<StartedLibrary, StartedLibrary?> Toward)
    {
        /// <summary>Each library from the one asked of to the one the program <paramref name="order"/> links.</summary>
        /// <param name="order">A program that links it.</param>
        public IEnumerable<StartedLibrary> WayTo(int order)
        {
            var way = new List<StartedLibrary>();

            for (var at = By[order]; at is not null; at = Toward[at])
            {
                Work.Step();
                way.Add(at);
            }

            way.Reverse();
            return way;
        }
    }

    /// <summary>What is made of a file by what names it itself.</summary>
    private sealed class Direct
    {
        public List<int> Programs { get; } = [];

        public List<StartedLibrary> Libraries { get; } = [];

        /// <summary>Those of <see cref="Libraries"/> it is compiled into.</summary>
        public HashSet<StartedLibrary> SourceOf { get; } = new(ReferenceEqualityComparer.Instance);

        public List<StartedReads> Parts { get; } = [];
    }

    /// <summary>Which of the definitions of one function each program takes.</summary>
    /// <param name="Id">Its id, by the definitions' holders.</param>
    /// <param name="Own">The programs that hold one in a file of their own.</param>
    /// <param name="First">By each other that holds one, the first library of its link that does.</param>
    /// <param name="By">Those programs, by that library.</param>
    /// <param name="Nearest">By each library that holds one, or links one that does, how far that is, and which.</param>
    /// <param name="Two">Those of them that come to more than one library that does.</param>
    /// <param name="Several">The programs with none of their own that link more than one that does.</param>
    private sealed record Taken(
        int Id,
        HashSet<int> Own,
        IReadOnlyDictionary<int, StartedLibrary> First,
        IReadOnlyDictionary<StartedLibrary, List<int>> By,
        IReadOnlyDictionary<StartedLibrary, (int Away, StartedLibrary Holder)> Nearest,
        IReadOnlySet<StartedLibrary> Two,
        HashSet<int> Several)
    {
        /// <summary>The programs that take what each holder holds, by its id, told as it is asked.</summary>
        public Dictionary<int, ProgramSet> Of { get; } = [];
    }
}
