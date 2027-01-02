using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>
/// What a value given in the file is made of, kept as the ways it comes by and never as a list of all of it: each part of the code
/// leads to what it takes itself alone - the names it reads to what gave them a value, a statement to the heads of the blocks around it
/// and to what may have left that code before it. Many values made of the same code share its ways, so the work, and what is kept, are
/// linear in the code.
/// </summary>
internal sealed partial class ScanSteps
{
    /// <summary>What a place on the way of a value is (<see cref="Way"/>).</summary>
    private enum WayKind
    {
        /// <summary>A value given, by its place among those asked of.</summary>
        Given,

        /// <summary>A statement, or the head of one of its blocks (<see cref="Part"/>), with all that has a say in it.</summary>
        Part,

        /// <summary>The same but for the functions it names that give a value themselves (<see cref="Called"/>).</summary>
        Bare,

        /// <summary>All a statement says, with what stands in its blocks.</summary>
        Whole,

        /// <summary>All a statement says of what its blocks run by: what stands in none of those of its own.</summary>
        Frame,

        /// <summary>The parameters a statement declares, those of one group in parentheses and of each before it.</summary>
        Parameters,

        /// <summary>The first items of a statement, up to one.</summary>
        ItemsTo,

        /// <summary>The items of a statement from one on.</summary>
        ItemsFrom,

        /// <summary>One stretch of a statement's own code.</summary>
        Piece,

        /// <summary>What stands in a block.</summary>
        Inside,

        /// <summary>One name a statement writes of a function that gives a value itself: what that gives is made of the call, and not of what the function does besides.</summary>
        Called,

        /// <summary>Those of a statement up to one.</summary>
        CalledTo,

        /// <summary>Those of a statement from one on.</summary>
        CalledFrom,

        /// <summary>The calls of a function, by its place among those asked of.</summary>
        Calls,

        /// <summary>What gives a name a value in a block (<see cref="Giving"/>).</summary>
        Gives,

        /// <summary>What gave a name one around a block.</summary>
        Above,

        /// <summary>What has the code of a block run.</summary>
        Around,

        /// <summary>A statement that may leave a function, by its place among those that may, and each before it.</summary>
        Leaves,

        /// <summary>A statement another goes on from, as an <c>else</c> does, and each before it.</summary>
        Before,
    }

    /// <summary>One place on the way of a value: what it is, and of what.</summary>
    private readonly record struct Way(WayKind Kind, int Of, int At = -1, string? Name = null);

    /// <summary>One item of a statement: a stretch of its own code, by its first token and the one past it, or one of its blocks, by where that begins and ends.</summary>
    private readonly record struct Item(int From, int To, int Block);

    /// <summary>The items of each statement asked of, in the order they stand, with where its parameters, or a group's rows and what its function takes of them, begin and end.</summary>
    private readonly Dictionary<int, (IReadOnlyList<Item> Items, IReadOnlyList<(int From, int To)> Taken)> _items = [];

    /// <summary>The statements that stand in each block, in order, once asked.</summary>
    private ILookup<int, int>? _standing;

    /// <summary>Where the code names a function that gives a value itself (<see cref="WayKind.Called"/>), by the token.</summary>
    private readonly Dictionary<int, Way> _called = [];

    /// <summary>The ways the values <paramref name="given"/> are made by.</summary>
    /// <param name="given">Each value: where it is given, by which of <paramref name="calls"/> its statement stands in a function called there, -1 for none, and the variables it is given to.</param>
    /// <param name="calls">For each function that gives one, each place it is called at, with the function that call stands in in turn, -1 for none.</param>
    /// <param name="named">Each place the code names some of those functions at, with which.</param>
    public ScanWays WaysOf(IReadOnlyList<(long At, int Function, IReadOnlyList<QualifiedName> Variables)> given, IReadOnlyList<IReadOnlyList<(long At, int Function)>> calls, IReadOnlyList<(long At, IReadOnlyList<int> Functions)> named)
    {
        // The names of such functions by the statement they are of, those of one function side by side.
        var called = new Dictionary<int, List<(int Token, IReadOnlyList<int> Functions)>>();

        foreach (var (at, functions) in named.OrderBy(name => name.Functions[0]).ThenBy(name => name.At))
        {
            Work.Step();

            if (PartAt(at) is { } part)
            {
                var names = called.TryGetValue(part.Step, out var held) ? held : called[part.Step] = [];
                _called[TokenAt(at)] = new Way(WayKind.Called, part.Step, names.Count);
                names.Add((TokenAt(at), functions));
            }
        }

        // Of each function a statement names, where its names begin and end there, those side by side.
        var runs = new Dictionary<(int Step, int Function), (int From, int To)>();

        foreach (var (step, names) in called)
        {
            foreach (var (at, name) in names.Index())
            {
                foreach (var function in Work.Each(name.Functions))
                {
                    if (!runs.TryGetValue((step, function), out var run))
                    {
                        runs[(step, function)] = (at, at + 1);
                    }
                    else if (run.To == at)
                    {
                        runs[(step, function)] = (run.From, at + 1);
                    }
                }
            }
        }

        var leads = new Dictionary<Way, List<(Way To, int Past)>>();
        var sets = Components.Of(Enumerable.Range(0, given.Count).Select(at => new Way(WayKind.Given, at)), way => (leads[way] = [.. Leads(way)]).Select(lead => lead.To)).ToList();
        var setOf = new Dictionary<Way, int>();
        var digests = new string[sets.Count];

        foreach (var (at, set) in sets.Index())
        {
            foreach (var way in set)
            {
                setOf[way] = at;
            }

            // Each set comes after those it leads to; a ring is told as one, its ways in the order the code stands, whichever of them is met first.
            digests[at] = FileContentHash.HalfOf(FileContentHash.OfText(string.Join('\n', set.OrderBy(way => way.Kind).ThenBy(way => way.Of).ThenBy(way => way.At).ThenBy(way => way.Name, StringComparer.Ordinal).SelectMany(way => leads[way]
                .Select(lead => string.Create(CultureInfo.InvariantCulture, $"{lead.Past} {(setOf[lead.To] is var to && to == at ? string.Empty : digests[to])}"))
                .Prepend(way.Kind == WayKind.Piece && ItemsOf(way.Of).Items[way.At] is var piece ? _scan.Spelled(piece.From, piece.To) : string.Empty)))));
        }

        var (table, numbers) = Table(sets, leads, setOf, at => given[at].Variables);

        return new ScanWays(
            [.. Enumerable.Range(0, given.Count).Select(at => digests[setOf[new Way(WayKind.Given, at)]])],
            table,
            place => (_called.TryGetValue(TokenAt(place), out var name) ? name : PieceAt(place)) is { } way && setOf.TryGetValue(way, out var set) ? numbers[set] : null);

        IEnumerable<(Way To, int Past)> Leads(Way way)
        {
            switch (way.Kind)
            {
                case WayKind.Given:
                    if (PartAt(given[way.Of].At) is { } part)
                    {
                        yield return (new Way(WayKind.Part, part.Step, part.Block), 0);
                    }

                    if (given[way.Of].Function is >= 0 and var function)
                    {
                        yield return (new Way(WayKind.Calls, function), 0);
                    }

                    break;

                case WayKind.Calls:
                    foreach (var to in Work.Each(calls[way.Of]).Select(call => PartAt(call.At)).OfType<Part>().Distinct().SelectMany(its => CalledBut(its.Step, way.Of).Prepend(new Way(WayKind.Bare, its.Step, its.Block))))
                    {
                        yield return (to, 0);
                    }

                    // The function is what its name was given last, where the code gives that one.
                    foreach (var name in Work.Each(calls[way.Of]).Select(call => TokenAt(call.At)).Where(name => name >= 0 && _stepOf[name] >= 0).DistinctBy(name => (NameOf(name), _stepOf[name])))
                    {
                        foreach (var read in Read(Function(NameOf(name)), _steps[_stepOf[name]].Block, _steps[_stepOf[name]].From))
                        {
                            yield return read;
                        }
                    }

                    foreach (var holder in Work.Each(calls[way.Of]).Select(call => call.Function).Where(holder => holder >= 0).Distinct())
                    {
                        yield return (new Way(WayKind.Calls, holder), 0);
                    }

                    break;

                case WayKind.Part:
                    yield return (new Way(WayKind.Bare, way.Of, way.At), 0);

                    if (called.ContainsKey(way.Of))
                    {
                        yield return (new Way(WayKind.CalledFrom, way.Of, 0), 0);
                    }

                    break;

                case WayKind.Whole:
                    yield return (new Way(WayKind.ItemsFrom, way.Of, 0), 0);

                    if (called.ContainsKey(way.Of))
                    {
                        yield return (new Way(WayKind.CalledFrom, way.Of, 0), 0);
                    }

                    break;

                case WayKind.Called:
                    var token = called[way.Of][way.At].Token;

                    foreach (var read in Read(NameOf(token), _steps[_stepOf[token]].Block, _steps[_stepOf[token]].From))
                    {
                        yield return read;
                    }

                    break;

                case WayKind.CalledTo:
                    yield return (new Way(WayKind.Called, way.Of, way.At), 0);

                    if (way.At > 0)
                    {
                        yield return (way with { At = way.At - 1 }, 0);
                    }

                    break;

                case WayKind.CalledFrom:
                    yield return (new Way(WayKind.Called, way.Of, way.At), 0);

                    if (way.At + 1 < called[way.Of].Count)
                    {
                        yield return (way with { At = way.At + 1 }, 0);
                    }

                    break;

                default:
                    foreach (var lead in LeadsOf(way))
                    {
                        yield return lead;
                    }

                    break;
            }
        }

        // The names the statement writes of such functions, but for those of this one: where a name may be of several functions, but for the first of its side by side.
        IEnumerable<Way> CalledBut(int step, int function)
        {
            var (from, to) = runs.GetValueOrDefault((step, function));

            if (from > 0)
            {
                yield return new Way(WayKind.CalledTo, step, from - 1);
            }

            if (called.TryGetValue(step, out var names) && to < names.Count)
            {
                yield return new Way(WayKind.CalledFrom, step, to);
            }
        }
    }

    /// <summary>
    /// The ways a name's value goes on by to the variables made of it: what each set of ways that lead to one another is taken by, told
    /// as one, and one that only hands on to one other left out as that other. By the number of each set told.
    /// </summary>
    private static (IReadOnlyList<ExtractWay> Table, IReadOnlyDictionary<int, int> Numbers) Table(IReadOnlyList<IReadOnlyList<Way>> sets, Dictionary<Way, List<(Way To, int Past)>> leads, Dictionary<Way, int> setOf, Func<int, IReadOnlyList<QualifiedName>> variables)
    {
        // What code stands in none of leads to nothing a change could come by.
        var holds = new bool[sets.Count];
        var takers = new List<int>[sets.Count];

        for (var at = 0; at < sets.Count; at++)
        {
            takers[at] = [];
            var to = sets[at].SelectMany(way => Work.Each(leads[way])).Select(lead => setOf[lead.To]).Where(other => other != at && holds[other]).Distinct().ToList();
            holds[at] = to.Count > 0 || sets[at].Any(way => way.Kind is WayKind.Piece or WayKind.Called);

            foreach (var other in to)
            {
                takers[other].Add(at);
            }
        }

        // What takes one comes after it, so is told before it here.
        var told = new int[sets.Count];
        var given = new List<QualifiedName>[sets.Count];

        for (var at = sets.Count - 1; at >= 0; at--)
        {
            takers[at] = [.. Work.Each(takers[at]).Select(taker => told[taker]).Distinct()];
            given[at] = [.. sets[at].Where(way => way.Kind == WayKind.Given).SelectMany(way => variables(way.Of)).Distinct()];
            told[at] = given[at].Count == 0 && takers[at] is [var only] ? only : at;
        }

        var order = Walk.Visit(Enumerable.Range(0, sets.Count).Where(at => sets[at].Any(way => way.Kind is WayKind.Piece or WayKind.Called)).Select(at => told[at]), at => at, at => takers[at]).ToList();
        var numberOf = order.Index().ToDictionary(one => one.Item, one => one.Index);

        return (
            [.. order.Select(at => new ExtractWay
            {
                To = takers[at].Count > 0 ? [.. takers[at].Select(taker => numberOf[taker])] : null,
                Variables = given[at].Count > 0 ? given[at] : null,
            })],
            Enumerable.Range(0, sets.Count).Where(at => numberOf.ContainsKey(told[at])).ToDictionary(at => at, at => numberOf[told[at]]));
    }

    /// <summary>What <paramref name="way"/> takes itself, of what the statements alone say, with how many of what it names stand before where it is taken.</summary>
    private IEnumerable<(Way To, int Past)> LeadsOf(Way way)
    {
        switch (way.Kind)
        {
            case WayKind.Bare:
                foreach (var to in way.At < 0 ? Said(way.Of) : Head(way.Of, way.At))
                {
                    yield return (to, 0);
                }

                // What a group's function takes of its rows, its own code may change.
                if (way.At > 0 && _blocks[way.At].Group)
                {
                    foreach (var name in ItemsOf(way.Of).Taken.SelectMany(run => Within(way.Of, run)).Where(to => to.Kind == WayKind.Piece).SelectMany(NamesOf).Distinct(StringComparer.Ordinal).Where(name => _giving.ContainsKey((name, way.At))))
                    {
                        yield return (new Way(WayKind.Gives, way.At, Name: name), 0);
                    }
                }

                var block = _steps[way.Of].Block;

                if (block > 0)
                {
                    yield return (new Way(WayKind.Around, block), 0);
                }

                if (_blocks[block].Function is > 0 and var function && _leaving.TryGetValue(function, out var leaving) && Bisect.First(leaving.Count, at => _steps[leaving[at]].From >= _steps[way.Of].From) is > 0 and var past)
                {
                    yield return (new Way(WayKind.Leaves, function, past - 1), 0);
                }

                break;

            case WayKind.Leaves:
                yield return (new Way(WayKind.Part, _leaving[way.Of][way.At]), 0);

                if (way.At > 0)
                {
                    yield return (way with { At = way.At - 1 }, 0);
                }

                break;

            case WayKind.Before:
                yield return (new Way(WayKind.Part, way.Of, _steps[way.Of].Blocks is [var first, ..] ? first : -1), 0);

                if (_steps[way.Of].Before is >= 0 and var before)
                {
                    yield return (new Way(WayKind.Before, before), 0);
                }

                break;

            case WayKind.Around:
                var holder = _blocks[way.Of].Step;
                yield return (new Way(WayKind.Part, holder, way.Of), 0);

                if (_steps[holder].Before is >= 0 and var earlier)
                {
                    yield return (new Way(WayKind.Before, earlier), 0);
                }

                // A function kept by a name runs where, and with what, that is named.
                if (_blocks[way.Of].Later && _names.TryGetValue(holder, out var named))
                {
                    foreach (var read in Read(NameOf(named), _steps[holder].Block, _steps[holder].From))
                    {
                        yield return read;
                    }
                }

                foreach (var leaves in Work.Each(_leavingLoop.GetValueOrDefault(way.Of) ?? []))
                {
                    yield return (new Way(WayKind.Part, leaves), 0);
                }

                break;

            case WayKind.Gives:
                var giving = _giving[(way.Name!, way.Of)];

                foreach (var gift in Work.Each(giving.Own))
                {
                    yield return (new Way(WayKind.Part, gift.Step, gift.Block), 0);
                }

                foreach (var within in Work.Each(giving.Within))
                {
                    yield return (new Way(WayKind.Gives, within, Name: way.Name), 0);
                }

                break;

            case WayKind.Above:
                foreach (var read in Read(way.Name!, _steps[_blocks[way.Of].Step].Block, _blocks[way.Of].Open))
                {
                    yield return read;
                }

                break;

            case WayKind.Frame:
                foreach (var (at, item) in Work.Each(ItemsOf(way.Of).Items.Index()).Where(item => item.Item.Block < 0 || _blocks[item.Item.Block].Holder >= 0))
                {
                    yield return (Of(way.Of, at, item), 0);
                }

                break;

            case WayKind.Parameters:
                var taken = ItemsOf(way.Of).Taken[way.At];

                foreach (var to in Within(way.Of, taken))
                {
                    yield return (to, 0);
                }

                if (way.At > 0)
                {
                    yield return (way with { At = way.At - 1 }, 0);
                }

                break;

            case WayKind.ItemsTo or WayKind.ItemsFrom:
                var items = ItemsOf(way.Of).Items;

                if (way.At >= 0 && way.At < items.Count)
                {
                    yield return (Of(way.Of, way.At, items[way.At]), 0);
                    yield return (way with { At = way.Kind == WayKind.ItemsTo ? way.At - 1 : way.At + 1 }, 0);
                }

                break;

            case WayKind.Inside:
                foreach (var step in Work.Each((_standing ??= _steps.Index().ToLookup(one => one.Item.Block, one => one.Index))[way.Of]))
                {
                    yield return (new Way(WayKind.Whole, step), 0);
                }

                break;

            case WayKind.Piece:
                foreach (var read in NamesOf(way).Distinct(StringComparer.Ordinal).SelectMany(name => Read(name, _steps[way.Of].Block, _steps[way.Of].From)))
                {
                    yield return read;
                }

                break;
        }
    }

    /// <summary>
    /// What gives <paramref name="name"/> the value code at the token <paramref name="from"/> of <paramref name="block"/> reads: what does
    /// in the nearest block around it where anything does, and in those of it that run with it; and so in each block around that, up to one
    /// that gave it one before, whatever it had. None at the file's top, whose names are the file's own.
    /// </summary>
    private IEnumerable<(Way To, int Past)> Read(string name, int block, int from)
    {
        if (!_own.Contains(name))
        {
            yield break;
        }

        if (Nearest(name, block) is not (> 0 and var nearest, var open))
        {
            yield break;
        }

        (block, from) = (nearest, nearest == block ? from : open);

        var giving = _giving[(name, block)];
        giving.Places ??= [.. giving.Own.Select(gift => gift.Block == block ? _blocks[block].Open : _steps[gift.Step].From).Concat(giving.Within.Select(within => _blocks[within].Open)).Order()];
        yield return (new Way(WayKind.Gives, block, Name: name), Bisect.First(giving.Places.Length, at => giving.Places[at] >= from));

        if (giving.Hiding < 0 || giving.Hiding >= from)
        {
            yield return (new Way(WayKind.Above, block, Name: name), 0);
        }
    }

    /// <summary>The nearest block around the code of <paramref name="block"/>, itself among them, in which something gives <paramref name="name"/> a value, with where the one in it opens that holds the code; 0 where none does. Looked for once a name and a block.</summary>
    private (int Block, int Open) Nearest(string name, int block)
    {
        var passed = new List<int>();
        var (at, open) = (block, 0);

        while (at > 0 && !_giving.ContainsKey((name, at)))
        {
            Work.Step();

            if (_nearest.TryGetValue((name, at), out var known))
            {
                (at, open) = known;
                break;
            }

            passed.Add(at);
            (at, open) = (_steps[_blocks[at].Step].Block, _blocks[at].Open);
        }

        foreach (var each in passed)
        {
            _nearest[(name, each)] = (at, open);
        }

        return (at, open);
    }

    private readonly Dictionary<(string Name, int Block), (int Block, int Open)> _nearest = [];

    /// <summary>All that the statement <paramref name="step"/> says itself: with what stands in its blocks, but where those are lines of their own that it does not declare.</summary>
    private IEnumerable<Way> Said(int step)
        => _lines && !(_steps[step].Blocks is [_] && Declared(_steps[step]) >= 0) ? [new Way(WayKind.Frame, step)] : [new Way(WayKind.ItemsFrom, step, 0)];

    /// <summary>What has the code of <paramref name="block"/>, of the statement <paramref name="step"/>, run, and with what.</summary>
    private IEnumerable<Way> Head(int step, int block)
    {
        var its = _blocks[block];
        var control = IsControl(_steps[step]);

        // A group's function, run once for each row it is given: the rows, and what the function takes of one. A declaration's: what it takes.
        if (its.Group || (its.Holder < 0 && !control))
        {
            var taken = ItemsOf(step).Taken;
            return Bisect.First(taken.Count, at => taken[at].From >= its.Open) is > 0 and var past ? [new Way(WayKind.Parameters, step, past - 1)] : [];
        }

        if (its.Holder < 0)
        {
            // A switch's cases stand among its statements: which one runs, its whole text says.
            return [First(_steps[step]) is "switch" or "match" ? new Way(WayKind.ItemsFrom, step, 0) : new Way(WayKind.Frame, step)];
        }

        // All the statement says but what is in the block.
        var items = ItemsOf(step).Items;
        var own = Bisect.First(items.Count, at => items[at].From > its.Open);

        return own < items.Count && items[own].Block == block ? [new Way(WayKind.ItemsTo, step, own - 1), new Way(WayKind.ItemsFrom, step, own + 1)] : [new Way(WayKind.ItemsFrom, step, 0)];
    }

    /// <summary>The items of the statement <paramref name="step"/> that stand in <paramref name="run"/>.</summary>
    private IEnumerable<Way> Within(int step, (int From, int To) run)
    {
        var items = ItemsOf(step).Items;

        for (var at = Bisect.First(items.Count, at => items[at].From >= run.From); at < items.Count && items[at].From < run.To; at++)
        {
            Work.Step();
            yield return Of(step, at, items[at]);
        }
    }

    private static Way Of(int step, int at, Item item) => item.Block < 0 ? new Way(WayKind.Piece, step, at) : new Way(WayKind.Inside, item.Block);

    /// <summary>What the stretch <paramref name="piece"/> names, but what it only gives a value: that too where its statement may change what it names, as <c>held = state</c> does, by which what changes the one changes the other.</summary>
    private IEnumerable<string> NamesOf(Way piece)
        => ItemsOf(piece.Of).Items[piece.At] is var run ? Names(run.From, run.To, _changing.Contains(GiftStep(piece.Of))) : [];

    /// <summary>
    /// The items of the statement <paramref name="step"/>: its own code, cut where one of its blocks stands and where what it takes begins and
    /// ends, and those blocks; none of what a group, a test or a hook in it runs, but where it is that itself.
    /// </summary>
    private (IReadOnlyList<Item> Items, IReadOnlyList<(int From, int To)> Taken) ItemsOf(int step)
    {
        if (_items.TryGetValue(step, out var known))
        {
            return known;
        }

        var its = _steps[step];
        var taken = Taken(its);
        var bounds = taken.SelectMany(run => new[] { run.From, run.To }).ToHashSet();
        var items = new List<Item>();
        var (begins, next) = (its.From, 0);

        for (var at = its.From; at < its.To;)
        {
            Work.Step();

            if (at > its.From && _skipped.TryGetValue(at, out var past))
            {
                Cut(at);
                begins = at = past;
            }
            else if (next < its.Blocks.Count && _blocks[its.Blocks[next]] is var block && block.Open <= at)
            {
                // One that stands in what is passed over is passed over with it.
                if (block.Open == at)
                {
                    Cut(at + 1);
                    items.Add(new Item(at + 1, block.Close, its.Blocks[next]));
                    begins = at = Math.Max(block.Close, at + 1);
                }

                next++;
            }
            else
            {
                if (bounds.Contains(at))
                {
                    Cut(at);
                }

                at++;
            }
        }

        Cut(its.To);
        return _items[step] = (items, taken);

        void Cut(int at)
        {
            if (at > begins)
            {
                items.Add(new Item(begins, at, -1));
                begins = at;
            }
        }
    }

    /// <summary>Where what the statement <paramref name="step"/> takes stands: the groups in parentheses before its body, its parameters where it declares a function; a group's rows, and what its function takes of one.</summary>
    private List<(int From, int To)> Taken(Step step)
    {
        var taken = new List<(int From, int To)>();
        var group = step.Group >= 0 ? _blocks[step.Group] : null;
        var before = group?.Call ?? (step.Blocks.FindLast(block => _blocks[block].Holder < 0) is > 0 and var last ? _blocks[last].Open : step.From);

        for (var at = step.From; at < before; at = _scan.Opens(at) ? Math.Max(_scan.Past(at), at + 1) : at + 1)
        {
            Work.Step();

            if (group is null ? _scan.Is(at, "(") : _scan.Opens(at) && _scan.Past(at) <= before)
            {
                taken.Add((at, Math.Min(_scan.Past(at), before)));
            }
        }

        if (group is not null)
        {
            taken.Add((group.Before + 1, group.Open));
        }

        return taken;
    }

    /// <summary>The stretch of a statement's own code the character at <paramref name="place"/> stands in; null where it stands in none, as in what a test in it runs.</summary>
    private Way? PieceAt(long place)
    {
        if (TokenAt(place) is not (>= 0 and var token) || _stepOf[token] is not (>= 0 and var step))
        {
            return null;
        }

        var items = ItemsOf(step).Items;
        var at = Bisect.First(items.Count, at => items[at].From > token) - 1;
        return at >= 0 && items[at].Block < 0 && token < items[at].To ? new Way(WayKind.Piece, step, at) : null;
    }
}

/// <summary>The ways the values given in a file are made by (<see cref="ScanSteps.WaysOf"/>).</summary>
/// <param name="Digests">For each value asked of, what tells all it is made of, itself among it, from another.</param>
/// <param name="Table">The ways, each by its place.</param>
/// <param name="At">The way what is named at a character has its say by; null where it has none in any of the values.</param>
internal sealed record ScanWays(IReadOnlyList<string> Digests, IReadOnlyList<ExtractWay> Table, Func<long, int?> At);
