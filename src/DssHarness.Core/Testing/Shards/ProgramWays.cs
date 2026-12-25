using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What each program of a leg's build runs of what changed (<see cref="CtestShards.Reached"/>): a program runs a change where
/// one way from it to where the program begins stands, every place of it, in files the program is made of - its own, those its
/// compiles read, those of the libraries it links. So two programs that each define a function of one name are told apart, and
/// so is one that takes a function of the tree's name from elsewhere. Where several of the files a program is made of define
/// one function, it runs the one its linker takes: its own files', else that of the first library of its link that holds one; where
/// which one a call comes to is the linker's or the loader's to decide, it runs none by that call, and is said (<see cref="Doubted"/>).
/// </summary>
/// <remarks>
/// <para>
/// One walk answers every program. A place is reached whole (<see cref="_whole"/>) where a way comes to it that every program
/// made of its file takes: nothing is said of the programs there. Places that lead to each other by such steps are one set
/// (<see cref="_sets"/>), for what comes to one comes to all. Only a step to a place some program is made of and that is
/// not made of the file it comes from, or that takes another definition, tells programs apart, and what is past it is held by
/// those made of both, a set of them (<see cref="Parted"/>) that is shared by each place it goes on to alone, never copied: made
/// again only where it meets another, or where fewer programs are made of the next place's file.
/// </para>
/// <para>
/// The work is the places, their steps and what the programs are made of, each once, however many programs link one library, but for
/// two things. Where the ways of programs told apart meet, it is the programs that meet there, once for each such place: what a chain
/// of places is reached by, each by one program more than the last, is told of each only so, and which of a name's definitions
/// each program takes is told of the programs that hold one, once for the names the same files define. And for each library what
/// changed comes to, or whose definitions are weighed so, it is the libraries and the programs that link it
/// (<see cref="MadePrograms.LinkersOf"/>).
/// </para>
/// </remarks>
internal sealed class ProgramWays
{
    private readonly AffectedAnswer _answer;
    private readonly HashSet<string> _begins;
    private readonly Dictionary<StartedLibrary, IReadOnlyList<(string File, bool Included)>> _beginnings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StartedReads, IReadOnlyList<string>> _mainsRead = new(ReferenceEqualityComparer.Instance);
    private readonly Memo<StartedLibrary, StartedLibrary?> _mains;
    private readonly StringComparer _paths;

    // Which programs are made of what.
    private readonly ProgramSets _of = new();
    private readonly MadePrograms _files;

    // The places of the answer, and after them those made here of the ends of a file, and of what a library runs as it loads.
    private readonly List<(IReadOnlyList<AffectedLink> From, ProgramSet Made)> _places = [];
    private readonly Dictionary<string, (int? Begins, int? All)> _endsOf;
    private readonly Dictionary<StartedReads, int> _endsRead = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<StartedLibrary, int> _loads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, List<StartedLibrary>> _loadedBy = [];

    // By each place, the last step of the shortest whole way to it and its length, and which set of places it is of; and by each
    // set, the changes that come to it whole, and what programs told apart it is reached by, with the step it shares them by.
    private readonly (AffectedLink By, int Length)?[] _wholeBy;
    private readonly int[] _setOf;
    private readonly List<IReadOnlyList<int>> _sets = [];
    private readonly List<int[]?> _whole = [];
    private readonly Parted?[] _parted;
    private readonly (AffectedLink By, int At, bool Cut)?[] _sharedBy;

    private readonly Dictionary<(Parted Of, int Made), Parted?> _cut = [];
    private readonly Dictionary<int, (IReadOnlyDictionary<int, Between> Toward, IReadOnlyDictionary<int, Between> Outward)> _around = [];
    private readonly Dictionary<int[], IReadOnlyList<AffectedChange>> _changes = new(ReferenceEqualityComparer.Instance);

    /// <summary>Walks what <paramref name="answer"/> says the changes come to, for every program of <paramref name="started"/>.</summary>
    /// <param name="started">What the leg's build makes, and what its units start.</param>
    /// <param name="answer">What the changes reach.</param>
    public ProgramWays(StartedPrograms started, AffectedAnswer answer)
    {
        _answer = answer;
        _begins = answer.Programs.ToHashSet(started.Files);
        _paths = started.Files;
        _files = new MadePrograms(started, _of);
        _endsOf = new(started.Files);
        Began = new(started.Files);

        // The library that begins a program that links each.
        _mains = new(
            library => _beginnings[library].Count > 0 ? [] : library.Links,
            (library, behind) => _beginnings[library].Count > 0 ? library : behind.FirstOrDefault(main => main is not null),
            _ => null,
            ReferenceEqualityComparer.Instance);

        foreach (var library in _files.Libraries)
        {
            _beginnings[library] =
            [
                .. Work.Each(library.Sources).Where(_begins.Contains).Select(file => (file, false)),
                .. Work.Each(library.Included).Concat(library.Through.SelectMany(MainsOf)).Where(_begins.Contains).Select(file => (file, true)),
            ];
        }

        foreach (var place in answer.Places)
        {
            Work.Step();
            _places.Add((place.From, MadeOf(place)));
        }

        Ends();

        _wholeBy = new (AffectedLink, int)?[_places.Count];
        _setOf = new int[_places.Count];

        var apart = Whole();

        _parted = new Parted?[_sets.Count];
        _sharedBy = new (AffectedLink, int, bool)?[_sets.Count];

        if (apart)
        {
            TellApart();
        }

        Doubted = Doubts();
    }

    /// <summary>Each file that a program weighed (<see cref="To"/>) begins in.</summary>
    public HashSet<string> Began { get; }

    /// <summary>Each program weighed that begins where a change comes to, by no way through its own files.</summary>
    public List<string> Cut { get; } = [];

    /// <summary>
    /// By each file of a library that calls what several files define, where one a change comes to is among them, the programs that
    /// hold that one and of which it is not told which the call comes to (<see cref="MadePrograms.Unsure"/>).
    /// </summary>
    public IReadOnlyList<(string File, IReadOnlyList<StartedProgram> Programs)> Doubted { get; }

    /// <summary>Each static library that runs what changed as an object of it is loaded, and that a program links: which objects of it a program holds no build says.</summary>
    public IEnumerable<StartedLibrary> Pulled
        => _loads.Where(library => library.Key.Kind == CMakeLibraryKind.Static && (_whole[_setOf[library.Value]] is not null || _parted[_setOf[library.Value]] is not null)).Select(library => library.Key);

    /// <summary>Each shared or module library that no program links and whose binary holds what changed comes to its end in: which program opens it no build says.</summary>
    public IEnumerable<StartedLibrary> Opened
        => Work.Each(_answer.Files).Select(file => _files.HolderOf(file.Path)).DistinctBy(holder => holder.Id).SelectMany(holder => _files.BinariesOf(holder).Keys)
            .Distinct<StartedLibrary>(ReferenceEqualityComparer.Instance).Where(library => _files.LinkersOf(library).Programs.IsNone);

    /// <summary>Whether a program begins in the file at <paramref name="path"/>.</summary>
    /// <param name="path">The file, from the tree's root.</param>
    public bool BeginsIn(string path) => _begins.Contains(path);

    /// <summary>Whether what a change comes to stands in a file of <paramref name="library"/>.</summary>
    /// <param name="library">A library of the build.</param>
    public bool Meets(StartedLibrary library)
        => (_met ??= Work.Each(_answer.Places.SelectMany(place => place.Files)).Distinct(_paths).Select(_files.HolderOf).DistinctBy(holder => holder.Id).SelectMany(holder => holder.In)
            .ToHashSet<StartedLibrary>(ReferenceEqualityComparer.Instance)).Contains(library);

    private HashSet<StartedLibrary>? _met;

    /// <summary>
    /// What <paramref name="program"/> runs of the changes: each of them, whether it begins by what they come to, the file that
    /// is in where it is one of its own or of what begins it, and a way from one to the program, each step a short line - the
    /// shortest of those every program made of its files takes, where one is. Null where it runs none. It begins in a
    /// <c>main</c> of its own files; where it has none, in the first library it links that holds one, those behind a shared one
    /// last; and where none does, code the build makes begins it, which may call any function of its own files that nothing read
    /// calls. Whatever begins it, it runs what each shared library it links runs as it loads.
    /// </summary>
    /// <param name="program">A program of the build.</param>
    public (IReadOnlyList<AffectedChange> Changes, bool Begins, string? File, IReadOnlyList<AffectedStep> Steps)? To(StartedProgram program)
    {
        var order = _files.OrderOf(program);
        var own = false;

        foreach (var path in Work.Each(program.Sources.Concat(program.Included).Concat(program.Through.SelectMany(MainsOf))))
        {
            if (_begins.Contains(path))
            {
                own = true;
                Began.Add(path);
            }
        }

        var library = own ? null
            : Work.Each(program.Links).FirstOrDefault(link => _beginnings[link].Count > 0)
                ?? Work.Each(program.Links).Select(_mains.Of).FirstOrDefault(main => main is not null);
        var begun = own || library is not null;

        // Where it may end: its own files, a library's that begins it, and what each shared one it links runs as it loads.
        var ends = program.Sources.Select(file => (Ends: EndsIn(file, all: !begun), File: (string?)file, Included: false, In: (StartedLibrary?)null))
            .Concat(program.Included.Select(file => (Ends: EndsIn(file, all: !begun), File: (string?)file, Included: true, In: (StartedLibrary?)null)))
            .Concat(program.Read.Select(file => (Ends: EndsIn(file, all: false), File: (string?)file, Included: true, In: (StartedLibrary?)null)))
            .Concat(program.Through.Where(_endsRead.ContainsKey).Select(part => (Ends: ((int?)_endsRead[part], (int?)_endsRead[part]), File: (string?)null, Included: false, In: (StartedLibrary?)null)))
            .Concat(library is null ? [] : _beginnings[library].Select(file => (Ends: EndsIn(file.File, all: false), File: (string?)file.File, file.Included, In: (StartedLibrary?)library)))
            .Concat((_loadedBy.GetValueOrDefault(order) ?? []).Select(loaded => (Ends: ((int?)_loads[loaded], (int?)_loads[loaded]), File: (string?)null, Included: false, In: (StartedLibrary?)loaded)));

        var (met, begins) = (false, false);
        var parts = new List<int[]>();
        (int At, Part? Of, int Length, string? File, bool Included, StartedLibrary? In)? best = null;

        foreach (var ((beginning, end), path, included, holding) in ends)
        {
            Work.Step();

            if (holding is not null && path is not null)
            {
                Began.Add(path);
            }

            met |= beginning is not null;
            begins |= beginning is { } first && (_whole[_setOf[first]] is not null || PartsAt(first, order).Count > 0);

            if (end is not { } at)
            {
                continue;
            }

            if (_whole[_setOf[at]] is { } whole)
            {
                parts.Add(whole);

                if (best is not { Of: null } shortest || _wholeBy[at]!.Value.Length < shortest.Length)
                {
                    best = (at, null, _wholeBy[at]!.Value.Length, path, included, holding);
                }
            }

            foreach (var part in PartsAt(at, order))
            {
                Work.Step();
                parts.Add(part.Changes);
                best ??= (at, part, 0, path, included, holding);
            }
        }

        if (best is not { } way)
        {
            if (met)
            {
                Cut.Add(program.Name);
            }

            return null;
        }

        var steps = WayTo(way.At, way.Of);

        steps.AddRange(StepsTo(program, order, way.File, way.Included, way.In));

        return (ChangesOf(SortedOrders.Union(parts, _answer.Changes.Count)), begins, way.File, steps);
    }

    /// <summary>The place of the ends of <paramref name="path"/> that begin a program, and that of those asked of: them, or <paramref name="all"/> of its ends.</summary>
    private (int? Begins, int? End) EndsIn(string path, bool all) => _endsOf.TryGetValue(path, out var ends) ? (ends.Begins, all ? ends.All : ends.Begins) : default;

    /// <summary>The files a program begins in of those that <paramref name="part"/> holds, told once for all that share it.</summary>
    private IReadOnlyList<string> MainsOf(StartedReads part)
        => _mainsRead.TryGetValue(part, out var mains) ? mains : _mainsRead[part] = [.. Work.Each(part.Included).Where(_begins.Contains)];

    // ---- The programs made of a file ----

    /// <summary>The programs made of a file <paramref name="place"/> stands in: every one, where it is in no one file.</summary>
    private ProgramSet MadeOf(AffectedPlace place)
    {
        if (place.Files.Count == 0)
        {
            return _of.All;
        }

        return _of.Joined(Work.Each(place.Files).Select(OfFile));
    }

    private ProgramSet OfFile(string file) => _files.MadeOf(_files.HolderOf(file));

    // ---- The places made here ----

    /// <summary>
    /// Makes one place of the ends of each file - of those that begin a program or run as it is loaded, and of all of them - and one
    /// of what each library runs as it loads, what the shared ones it links do among it: so what each program of a file or of a
    /// library comes to there is asked of one place, however many ends or programs there are.
    /// </summary>
    private void Ends()
    {
        var loading = new Dictionary<StartedLibrary, List<AffectedLink>>(ReferenceEqualityComparer.Instance);
        var reading = new Dictionary<StartedReads, List<AffectedLink>>(ReferenceEqualityComparer.Instance);

        foreach (var file in _answer.Files)
        {
            Work.Step();

            var made = OfFile(file.Path);
            var begins = Ending(file.Ends.Where(end => end.Begins), made);
            var others = file.Ends.Where(end => !end.Begins).ToList();
            var all = others.Count == 0 ? begins : Ending(others, made, begins);

            _endsOf[file.Path] = (begins, all);

            foreach (var part in begins is null ? [] : Work.Each(_files.PartsOf(file.Path)))
            {
                Into(reading, part).Add(new AffectedLink(begins, null, [new AffectedStep(CodeGraphIds.FileId(file.Path), file.Path, "is included by a precompiled header")]));
            }

            if (Ending(file.Ends.Where(end => end.Loads), made) is not { } loads)
            {
                continue;
            }

            foreach (var library in Work.Each(_files.HolderOf(file.Path).In).Where(library => library.Kind != CMakeLibraryKind.Module))
            {
                Into(loading, library).Add(new AffectedLink(loads, null, [SourceOf(file.Path, !_files.IsSourceOf(file.Path, library), library.Target)]));
            }
        }

        foreach (var (part, from) in reading)
        {
            _endsRead[part] = _places.Count;
            _places.Add((from, _files.MadeOf(_files.HolderOf(part))));
        }

        // Each library that runs one of those, for the programs that link it by themselves or by a library between.
        foreach (var (library, from) in loading)
        {
            var linking = _files.LinkersOf(library).Programs;

            _loads[library] = _places.Count;
            _places.Add((from, linking));

            foreach (var order in library.Kind == CMakeLibraryKind.Shared ? Work.Each(linking.Orders) : [])
            {
                Into(_loadedBy, order).Add(library);
            }
        }

        int? Ending(IEnumerable<AffectedEnd> ends, ProgramSet made, int? also = null)
        {
            List<AffectedLink> from = [.. Work.Each(ends).Select(end => new AffectedLink(end.At, null, []))];

            if (also is { } at)
            {
                from.Add(new AffectedLink(at, null, []));
            }

            if (from.Count == 0)
            {
                return null;
            }

            _places.Add((from, made));
            return _places.Count - 1;
        }
    }

    // ---- The walk ----

    private bool Leads(AffectedLink link) => link.Place is { } from && !_places[from].Made.IsNone;

    /// <summary>Whether <paramref name="link"/> tells no programs apart: every program made of the place <paramref name="to"/> is made of the one it is from, takes what is defined there, and is told to run what it comes to.</summary>
    private bool Keeps(AffectedLink link, int to)
    {
        var (from, made) = (_places[link.Place!.Value].Made, _places[to].Made);

        return DefinedBy(link, to) is null && UnsureOf(link, to) is null && (ReferenceEquals(from, made) || (!ReferenceEquals(made, _of.All) && _of.Common(from, made).Count == made.Count));
    }

    /// <summary>The programs <paramref name="link"/> goes on to the place <paramref name="to"/> with, whichever come to where it is from.</summary>
    private ProgramSet Through(AffectedLink link, int to)
        => DefinedBy(link, to) is { } file ? _of.Common(_places[to].Made, _files.Taking(_answer.Places[to].Defined, file))
            : UnsureOf(link, to) is { } unsure ? _of.Without(_places[to].Made, unsure)
            : _places[to].Made;

    /// <summary>The programs of which it is not told whether they take <paramref name="link"/>, a call in the file the place <paramref name="to"/> stands in of what several files define; null where there is none.</summary>
    private ProgramSet? UnsureOf(AffectedLink link, int to)
        => to < _answer.Places.Count && link.Place is { } from && from < _answer.Places.Count && _answer.Places[from].Defined is { Count: > 1 } defined
            && _of.Joined(_answer.Places[to].Files.Select(file => _files.Unsure(defined, _files.HolderOf(file)))) is { IsNone: false } unsure ? unsure : null;

    /// <summary>The file whose definition <paramref name="link"/> is from, where it leads to the place <paramref name="to"/> as one of several of one name; null of any other step.</summary>
    private string? DefinedBy(AffectedLink link, int to)
        => to < _answer.Places.Count && _answer.Places[to].Defined.Count > 1 && link.Place is { } from && _answer.Places[from].Files is [var file] ? file : null;

    /// <summary>
    /// Tells the sets of places that lead to each other by steps that tell no programs apart, what comes to each whole, and the
    /// shortest such way to each place; answers whether another step leads on from one.
    /// </summary>
    private bool Whole()
    {
        var onward = new List<(int To, AffectedLink By)>?[_places.Count];
        var into = new List<int>[_places.Count];
        var first = new List<int>[_places.Count];
        var parts = new List<int>();
        var open = new Queue<int>();

        for (var at = 0; at < _places.Count; at++)
        {
            Work.Step();
            (into[at], first[at]) = ([], []);

            if (_places[at].Made.IsNone)
            {
                continue;
            }

            foreach (var link in _places[at].From)
            {
                Work.Step();

                if (link.Change is { } change)
                {
                    first[at].Add(change);

                    if (_wholeBy[at] is null)
                    {
                        _wholeBy[at] = (link, 1);
                        open.Enqueue(at);
                    }
                }
                else if (Leads(link))
                {
                    var from = link.Place!.Value;

                    if (Keeps(link, at))
                    {
                        into[at].Add(from);
                        (onward[from] ??= []).Add((at, link));
                    }
                    else
                    {
                        parts.Add(from);
                    }
                }
            }
        }

        while (open.TryDequeue(out var at))
        {
            foreach (var (to, by) in onward[at] ?? [])
            {
                Work.Step();

                if (_wholeBy[to] is null)
                {
                    _wholeBy[to] = (by, _wholeBy[at]!.Value.Length + 1);
                    open.Enqueue(to);
                }
            }
        }

        // Each set of places that lead to each other after all that lead to it: they are come to by the same changes.
        foreach (var set in Components.Of(Enumerable.Range(0, _places.Count), at => into[at]))
        {
            foreach (var at in set)
            {
                Work.Step();
                _setOf[at] = _sets.Count;
            }

            var changes = SortedOrders.Union(
                [
                    .. set.Select(at => first[at]).Where(own => own.Count > 0).Select(own => own.Distinct().Order().ToArray()),
                    .. set.SelectMany(at => into[at]).Where(from => _setOf[from] != _sets.Count).Select(from => _whole[_setOf[from]]).OfType<int[]>(),
                ],
                _answer.Changes.Count);

            _sets.Add(set);
            _whole.Add(changes.Length == 0 ? null : changes);
        }

        return parts.Exists(from => _whole[_setOf[from]] is not null);
    }

    /// <summary>Tells what programs told apart come to each set of places by, each after all that lead to it; those that lead to each other pass on what is new to each until nothing is.</summary>
    private void TellApart()
    {
        foreach (var round in Components.Of(Enumerable.Range(0, _sets.Count), set => Into(set).Select(step => _setOf[step.Link.Place!.Value])))
        {
            if (round.Count == 1)
            {
                Meet(round[0]);
            }
            else
            {
                Around(round);
            }
        }
    }

    /// <summary>Each step from a place of another set to one of the set <paramref name="set"/>, with that one.</summary>
    private IEnumerable<(int At, AffectedLink Link)> Into(int set)
        => _sets[set].Where(at => !_places[at].Made.IsNone)
            .SelectMany(at => Work.Each(_places[at].From).Where(link => Leads(link) && _setOf[link.Place!.Value] != set).Select(link => (at, link)));

    /// <summary>The programs told apart by <paramref name="link"/> of those that all come to where it is from, as they come to the place <paramref name="at"/>; null where it tells none apart, or none goes on.</summary>
    private Part? Apart(int at, AffectedLink link)
        => _whole[_setOf[link.Place!.Value]] is { } whole && !Keeps(link, at) && IsMore(_setOf[at], whole)
            && _of.Common(_places[link.Place!.Value].Made, Through(link, at)) is { IsNone: false } both
                ? new Part(both, whole, link, at, null)
                : null;

    /// <summary>What of <paramref name="parted"/>, which stands where <paramref name="link"/> is from, comes to the place <paramref name="at"/>, each a part that came by that step.</summary>
    private IEnumerable<Part> Onward(Parted parted, int at, AffectedLink link)
        => CutTo(parted, Through(link, at)) is not { } held ? []
            : Work.Each(held.Parts).Select(part => new Part(part.Of, part.Changes, link, at, ReferenceEquals(held, parted) ? part : part.Was));

    /// <summary>
    /// Tells what programs told apart come to the set of places <paramref name="set"/> by, from each place that leads to it: where that
    /// is one such set of programs alone, it is shared as it is.
    /// </summary>
    private void Meet(int set)
    {
        var apart = new List<Part>();
        var shared = new List<(Parted Of, Parted Held, int At, AffectedLink By)>();
        var seen = new HashSet<Parted>(ReferenceEqualityComparer.Instance);

        foreach (var (at, link) in Into(set))
        {
            if (Apart(at, link) is { } part)
            {
                apart.Add(part);
            }

            if (_parted[_setOf[link.Place!.Value]] is { } parted && CutTo(parted, Through(link, at)) is { } held && seen.Add(held))
            {
                shared.Add((parted, held, at, link));
            }
        }

        if (apart.Count == 0 && shared.Count < 2)
        {
            if (shared is [var one])
            {
                (_parted[set], _sharedBy[set]) = (one.Held, (one.By, one.At, !ReferenceEquals(one.Of, one.Held)));
            }

            return;
        }

        var holding = new Holding(this, set);

        foreach (var part in apart.Concat(shared.SelectMany(from => Onward(from.Of, from.At, from.By))))
        {
            _ = holding.Add(part);
        }

        _parted[set] = holding.Held;
    }

    /// <summary>
    /// Tells the same of sets of places that lead to each other, <paramref name="round"/>: what comes to each from outside, then
    /// what is new to one is passed on to those it leads to, and only that, until nothing is new to any.
    /// </summary>
    private void Around(IReadOnlyList<int> round)
    {
        var holdings = round.ToDictionary(set => set, set => new Holding(this, set));
        var leads = new Dictionary<int, List<(int At, AffectedLink Link)>>();
        var fresh = new Dictionary<int, List<Part>>();
        var open = new Queue<int>();

        foreach (var set in round)
        {
            foreach (var (at, link) in Into(set))
            {
                var from = _setOf[link.Place!.Value];

                if (Apart(at, link) is { } part)
                {
                    Come(set, part);
                }

                if (holdings.ContainsKey(from))
                {
                    Into(leads, from).Add((at, link));
                }
                else if (_parted[from] is { } parted)
                {
                    foreach (var one in Onward(parted, at, link))
                    {
                        Come(set, one);
                    }
                }
            }
        }

        while (open.TryDequeue(out var set))
        {
            _ = fresh.Remove(set, out var added);

            var parted = new Parted(added!);

            foreach (var (at, link) in leads.GetValueOrDefault(set) ?? [])
            {
                foreach (var part in Onward(parted, at, link))
                {
                    Come(_setOf[at], part);
                }
            }
        }

        foreach (var (set, holding) in holdings)
        {
            _parted[set] = holding.Held;
        }

        void Come(int set, Part part)
        {
            foreach (var added in holdings[set].Add(part))
            {
                if (!fresh.TryGetValue(set, out var own))
                {
                    fresh[set] = own = [];
                    open.Enqueue(set);
                }

                own.Add(added);
            }
        }
    }

    /// <summary>Whether <paramref name="changes"/> hold any that do not come to the set of places <paramref name="set"/> whole.</summary>
    private bool IsMore(int set, int[] changes)
        => _whole[set] is not { } whole || !ReferenceEquals(SortedOrders.Union([whole, changes], _answer.Changes.Count), whole);

    /// <summary>
    /// What of <paramref name="parted"/> the programs <paramref name="made"/> hold, told once for the two, by the fewer of its parts
    /// and those programs: itself where they hold all of it; null where they hold none.
    /// </summary>
    private Parted? CutTo(Parted parted, ProgramSet made)
    {
        if (ReferenceEquals(made, _of.All))
        {
            return parted;
        }

        if (_cut.TryGetValue((parted, made.Id), out var cut))
        {
            return cut;
        }

        List<Part> parts;

        if (made.Count < parted.Parts.Count)
        {
            var held = new Dictionary<Part, List<int>>(ReferenceEqualityComparer.Instance);

            foreach (var order in Work.Each(made.Orders))
            {
                foreach (var part in Work.Each(parted.Holding(order)))
                {
                    Into(held, part).Add(order);
                }
            }

            parts = [.. held.Select(part => part.Key with { Of = part.Value.Count == part.Key.Of.Count ? part.Key.Of : _of.Of(part.Value), Was = part.Key })];
        }
        else
        {
            parts = [.. Work.Each(parted.Parts).Select(part => part with { Of = _of.Common(part.Of, made), Was = part }).Where(part => !part.Of.IsNone)];
        }

        var same = parts.Count == parted.Parts.Count && parts.TrueForAll(part => part.Of.Count == part.Was!.Of.Count);

        return _cut[(parted, made.Id)] = same ? parted : parts.Count == 0 ? null : new Parted(parts);
    }

    // ---- What is not told ----

    private IReadOnlyList<(string File, IReadOnlyList<StartedProgram> Programs)> Doubts()
    {
        var doubted = new Dictionary<string, HashSet<int>>(_paths);
        var holding = new Dictionary<int, ProgramSet>();

        for (var at = 0; at < _answer.Places.Count; at++)
        {
            foreach (var link in Work.Each(_answer.Places[at].From))
            {
                if (UnsureOf(link, at) is not { } unsure)
                {
                    continue;
                }

                var from = link.Place!.Value;

                // Those that hold one of the definitions a change comes to: it comes to each place of the answer.
                if (!holding.TryGetValue(from, out var programs))
                {
                    holding[from] = programs = _of.Joined(Work.Each(_answer.Places[from].From).Select(definition => definition.Place).OfType<int>().Where(definition => _answer.Places[definition].Files.Count > 0).Select(definition => _places[definition].Made));
                }

                if (_of.Common(_of.Common(programs, unsure), _places[at].Made) is { IsNone: false } both)
                {
                    foreach (var file in _answer.Places[at].Files)
                    {
                        if (!doubted.TryGetValue(file, out var known))
                        {
                            doubted[file] = known = [];
                        }

                        known.UnionWith(Work.Each(both.Orders));
                    }
                }
            }
        }

        return [.. doubted.Select(one => (one.Key, (IReadOnlyList<StartedProgram>)[.. one.Value.Order().Select(order => _files.Programs[order])]))];
    }

    // ---- What a program is answered ----

    private IReadOnlyList<Part> PartsAt(int at, int order) => _parted[_setOf[at]]?.Holding(order) ?? [];

    /// <summary>The way to the place <paramref name="at"/> from a change, each step a line: as <paramref name="part"/> came, where it is told apart, back to where it came whole.</summary>
    private List<AffectedStep> WayTo(int at, Part? part)
    {
        var back = new List<AffectedLink>();

        while (part is not null)
        {
            Work.Step();

            var (by, entered, was) = _sharedBy[_setOf[at]] is { } shared ? (shared.By, shared.At, shared.Cut ? part.Was : part) : (part.By, part.At, part.Was);

            back.AddRange(Within(entered, at));
            back.Add(by);
            at = by.Place!.Value;
            part = was;
        }

        while (_wholeBy[at] is var (by, _))
        {
            Work.Step();
            back.Add(by);

            if (by.Place is not { } from)
            {
                break;
            }

            at = from;
        }

        var steps = new List<AffectedStep>();

        for (var each = back.Count - 1; each >= 0; each--)
        {
            back[each].Onto(steps);
        }

        return steps;
    }

    /// <summary>
    /// The steps from the place <paramref name="from"/> to the place <paramref name="to"/>, last first, both of one set of places
    /// that lead to each other: by way of one place of the set, the ways to it and from it told once for them all, and with no round.
    /// </summary>
    private IEnumerable<AffectedLink> Within(int from, int to)
    {
        if (from == to)
        {
            return [];
        }

        var set = _setOf[from];

        if (!_around.TryGetValue(set, out var around))
        {
            _around[set] = around = AroundOf(set);
        }

        var steps = new List<Between>();
        var outward = new List<Between>();

        for (var at = from; around.Toward.TryGetValue(at, out var step); at = step.To)
        {
            Work.Step();
            steps.Add(step);
        }

        for (var at = to; around.Outward.TryGetValue(at, out var step); at = step.From)
        {
            Work.Step();
            outward.Add(step);
        }

        outward.Reverse();
        steps.AddRange(outward);

        // Each place is gone on from by the last step that leaves it, so no way goes round.
        var leaving = new Dictionary<int, Between>();

        foreach (var step in steps)
        {
            leaving[step.From] = step;
        }

        var back = new List<AffectedLink>();

        for (var at = from; at != to; at = leaving[at].To)
        {
            back.Add(leaving[at].Link);
        }

        back.Reverse();
        return back;
    }

    /// <summary>By each place of the set <paramref name="set"/> but its first, the next step on the shortest way to that one, and the last step of the shortest way from it.</summary>
    private (IReadOnlyDictionary<int, Between> Toward, IReadOnlyDictionary<int, Between> Outward) AroundOf(int set)
    {
        var (into, onward) = (new Dictionary<int, List<Between>>(), new Dictionary<int, List<Between>>());
        var middle = _sets[set][0];

        foreach (var at in _sets[set])
        {
            foreach (var link in Work.Each(_places[at].From))
            {
                if (link.Place is { } from && _setOf[from] == set)
                {
                    var step = new Between(from, at, link);

                    Into(into, at).Add(step);
                    Into(onward, from).Add(step);
                }
            }
        }

        return (Tree(into, step => step.From), Tree(onward, step => step.To));

        IReadOnlyDictionary<int, Between> Tree(Dictionary<int, List<Between>> steps, Func<Between, int> next)
        {
            var by = new Dictionary<int, Between>();
            var open = new Queue<int>([middle]);

            while (open.TryDequeue(out var at))
            {
                foreach (var step in Work.Each(steps.GetValueOrDefault(at) ?? []))
                {
                    if (next(step) != middle && by.TryAdd(next(step), step))
                    {
                        open.Enqueue(next(step));
                    }
                }
            }

            return by;
        }
    }

    /// <summary>The changes of <paramref name="orders"/>, one list for one set of them.</summary>
    private IReadOnlyList<AffectedChange> ChangesOf(int[] orders)
        => _changes.TryGetValue(orders, out var known) ? known : _changes[orders] = [.. Work.Each(orders).Select(order => _answer.Changes[order])];

    /// <summary>The steps from the file at <paramref name="file"/> - or from what <paramref name="library"/> runs as it loads, where it is none - to <paramref name="program"/>, each a short line.</summary>
    private IEnumerable<AffectedStep> StepsTo(StartedProgram program, int order, string? file, bool included, StartedLibrary? library)
    {
        if (file is not null)
        {
            yield return SourceOf(file, included, library?.Target ?? program.Target!);
        }

        if (library is not null)
        {
            var way = _files.LinkersOf(library).WayTo(order).ToList();

            for (var at = 0; at < way.Count; at++)
            {
                yield return new AffectedStep($"target:{way[at].Target}", $"'{way[at].Target}'", $"is linked by '{(at + 1 < way.Count ? way[at + 1].Target : program.Target)}'");
            }
        }

        yield return new AffectedStep($"target:{program.Target}", $"'{program.Target}'", $"makes {program.Name}");
    }

    private static AffectedStep SourceOf(string file, bool included, string target)
        => new(CodeGraphIds.FileId(file), file, included ? $"is included by a source of '{target}'" : $"is a source of '{target}'");

    private static List<TItem> Into<TKey, TItem>(Dictionary<TKey, List<TItem>> of, TKey key)
        where TKey : notnull
    {
        if (!of.TryGetValue(key, out var held))
        {
            of[key] = held = [];
        }

        return held;
    }

    /// <summary>A step between two places of one set.</summary>
    private sealed record Between(int From, int To, AffectedLink Link);

    /// <summary>
    /// What a set of places holds of programs told apart while it is told: the programs that came first as they came, and a program at
    /// a time once others do. The step a program came by first is kept, so no way goes round.
    /// </summary>
    /// <param name="ways">The walk.</param>
    /// <param name="set">The set of places.</param>
    private sealed class Holding(ProgramWays ways, int set)
    {
        private readonly Dictionary<int, Part> _each = [];
        private Part? _only;

        /// <summary>What it holds; null where that is nothing.</summary>
        public Parted? Held => _only is not null ? new Parted([_only]) : _each.Count == 0 ? null : new Parted([.. _each.Values]);

        /// <summary>Holds <paramref name="part"/>, and answers what of it was not held yet, of programs and of changes.</summary>
        /// <param name="part">Programs that come to it.</param>
        public IReadOnlyList<Part> Add(Part part)
        {
            Work.Step();

            if (!ways.IsMore(set, part.Changes))
            {
                return [];
            }

            if (_only is null && _each.Count == 0)
            {
                _only = part;
                return [part];
            }

            if (_only is { } only)
            {
                // The same programs again, or some of them: held together still where that says of them what all of them have.
                if (ways._of.Common(part.Of, only.Of).Count == part.Of.Count)
                {
                    if (New(only, part) is not { } more)
                    {
                        return [];
                    }

                    if (part.Of.Count == only.Of.Count)
                    {
                        _only = only with { Changes = more.All };
                        return [more.Added];
                    }
                }

                foreach (var order in Work.Each(only.Of.Orders))
                {
                    _each[order] = only with { Of = ways._of.Alone(order) };
                }

                _only = null;
            }

            var added = new List<Part>();

            foreach (var order in Work.Each(part.Of.Orders))
            {
                if (!_each.TryGetValue(order, out var own))
                {
                    _each[order] = own = part with { Of = ways._of.Alone(order) };
                    added.Add(own);
                }
                else if (New(own, part) is { } more)
                {
                    _each[order] = own with { Changes = more.All };
                    added.Add(more.Added with { Of = own.Of });
                }
            }

            return added;
        }

        /// <summary>All the changes of the two, and <paramref name="part"/> with those <paramref name="own"/> has not; null where it has all.</summary>
        private (int[] All, Part Added)? New(Part own, Part part)
        {
            var all = SortedOrders.Union([own.Changes, part.Changes], ways._answer.Changes.Count);

            return ReferenceEquals(all, own.Changes) ? null
                : (all, own.Changes.Length + part.Changes.Length == all.Length ? part : part with { Changes = [.. Work.Each(part.Changes).Except(own.Changes)] });
        }
    }

    /// <summary>What programs told apart a set of places is reached by.</summary>
    /// <param name="parts">The parts.</param>
    private sealed class Parted(IReadOnlyList<Part> parts)
    {
        private Dictionary<int, List<Part>>? _of;

        public IReadOnlyList<Part> Parts { get; } = parts;

        /// <summary>The parts that hold the program <paramref name="order"/>; each part's programs are indexed once.</summary>
        /// <param name="order">A program's order.</param>
        public IReadOnlyList<Part> Holding(int order)
        {
            if (_of is null)
            {
                _of = [];

                foreach (var part in Parts)
                {
                    foreach (var each in Work.Each(part.Of.Orders))
                    {
                        Into(_of, each).Add(part);
                    }
                }
            }

            return _of.GetValueOrDefault(order) ?? [];
        }
    }

    /// <summary>Programs that come to a set of places by one way.</summary>
    /// <param name="Of">The programs.</param>
    /// <param name="Changes">The changes they come from, by their orders.</param>
    /// <param name="By">The last step to the set, where what the set holds is its own.</param>
    /// <param name="At">The place of the set that step leads to.</param>
    /// <param name="Was">What they were part of at the set before that; null where that was come to whole.</param>
    private sealed record Part(ProgramSet Of, int[] Changes, AffectedLink By, int At, Part? Was);
}
