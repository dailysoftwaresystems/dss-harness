using System.Globalization;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's step instances as one tree, each held by a link to the instance it stands in: the one owner of every question
/// about an instance id's structure - the scope that holds it, the name and visit it is held under, the iteration or the
/// item it is, the work item it is a step of, whether two are visits of one step, how two are ordered, the declaration it
/// is of and its whole spelling. Every question is answered by following links, never by taking an id apart, so an id
/// this tree makes says nothing of how deep it sits, and each question takes one step of work but those that walk the
/// instances around one, each linear in the depth: its spelling, its declaration's path, the order of two, what each
/// instance around some holds, the id a spelling reads to and the ids of an instance's work.
/// </summary>
/// <remarks>
/// <para>
/// A run this build begins names its instances by keys (<see cref="Keyed"/>, <see cref="FlowInstanceId.IsKey"/>): the
/// <see cref="OrchestratorLayout.StepDirectoryMark"/> and the first <see cref="OrchestratorLayout.StepDirectoryDigits"/>
/// lower-case hexadecimal digits of the SHA-256 digest of the key of the instance it stands in, a <c>/</c> and its own
/// mark as an earlier release spelt it - a member's name with its visit from the second (<c>fix</c>, <c>fix+2</c>), an
/// iteration's <c>#n</c>, an item's <c>[n]</c>. So a key is one length however deep it sits, made in one step from its
/// parent's, and the same in every session that makes it: a resume and a rerun name each instance as the session before
/// did, with nothing stored but the links themselves.
/// </para>
/// <para>
/// A run an earlier release began names its instances as that release did, by their whole dotted spelling
/// (<see cref="FlowInstanceId"/>: <c>rounds#2.items[2].fix#3.review.correctness</c>), and is read and goes on so forever:
/// such a tree spells each instance it makes, and a spelt id it does not hold yet is read from its text, segment by
/// segment from the run's top, the first time a question names it. A key a spelling tree is asked of, a spelling a keyed
/// tree is asked of, and a key a keyed tree neither made nor read name nothing it holds, and are refused.
/// </para>
/// <para>
/// An instance is one of three kinds: a member of a scope - the run's top, a block's visit, a loop's iteration or item -
/// held under a name and a visit, whose parent is that scope's instance (none at the top); or an iteration of a
/// <c>repeat</c>, or an item of a <c>forEach</c>, whose parent is the loop's own visit, held under that visit's name and
/// visit with its count beside them. An iteration or an item and its loop's visit are one segment of a spelling
/// (<c>rounds+2#1</c>), and the scope of that segment is the one its loop's visit is a member of.
/// </para>
/// </remarks>
/// <param name="keyed">
/// Whether the instances the tree makes are named by keys - a run this build begins - or spelt as an earlier release spelt
/// them - a run such a release began, which goes on as it began.
/// </param>
public sealed class FlowInstanceTree(bool keyed)
{
    /// <summary>
    /// The tree a reader of a run's records asks of the ids they hold, in the form they name their instances: by keys
    /// where the first does (<see cref="FlowInstanceId.IsKey"/>), spelt otherwise - every id of one run is of one form.
    /// A keyed run's instances are held by the links its step records keep, by those a redirect it owes keeps of the steps
    /// it resets that are not drawn yet (<see cref="FlowRedirectRecord.Links"/>), and by those <c>updates.jsonl</c> keeps of
    /// the instances it names and of each they stand in (<see cref="FlowUpdatesFile.Links"/>) - an iteration or a round an
    /// update added before it opened among them, which no step record holds yet - so what <c>updates.jsonl</c> names is held
    /// whatever <paramref name="flow"/>, read before it or not there, was short of. Linear in the links.
    /// </summary>
    /// <param name="flow">The run's state; null where the reader holds none, and the updates' links say which form the ids are of.</param>
    /// <param name="updates">The run's plan updates; null where the reader holds none.</param>
    public static FlowInstanceTree Of(FlowFile? flow, FlowUpdatesFile? updates = null)
        => Holding(flow, updates, keyed: flow?.Steps is { Count: > 0 } steps ? FlowInstanceId.IsKey(steps[0].Instance) : updates?.Links is not null);

    /// <summary>
    /// The tree a session of a run makes its instances in (<see cref="FlowCoordinator"/>): by keys, as every run this
    /// build begins names them, whatever its records are short of - and, of a run that records instances already, in the
    /// form its records name them, so a run an earlier release began goes on under the spellings it began with: one run's
    /// ids are all of one form. Holds what the run's records link (<see cref="Of"/>).
    /// </summary>
    /// <param name="flow">The run's state the session goes on from; null for a run that begins.</param>
    /// <param name="updates">The run's plan updates; null where it has none.</param>
    public static FlowInstanceTree OfSession(FlowFile? flow, FlowUpdatesFile? updates = null)
        => flow?.Steps is { Count: > 0 } ? Of(flow, updates) : Holding(flow, updates, keyed: true);

    /// <summary>A tree of the form <paramref name="keyed"/> says, holding what the run's records link where its ids are keys.</summary>
    private static FlowInstanceTree Holding(FlowFile? flow, FlowUpdatesFile? updates, bool keyed)
    {
        var tree = new FlowInstanceTree(keyed);

        if (keyed)
        {
            tree.Hold(
            [
                .. (flow?.Steps ?? []).Select(step => (step.Instance, step.Parent, step.Mark)),
                .. (flow?.Redirects ?? []).SelectMany(redirect => redirect.Links ?? []).Concat(updates?.Links ?? []).Select(link => (link.Instance, link.Parent, (string?)link.Mark)),
            ]);
        }

        return tree;
    }

    /// <summary>
    /// The link a record of <paramref name="id"/> keeps, for a reader of a run this build began to hold it again
    /// (<see cref="Hold"/>): the id of the instance it stands in - null at the run's top - and its own mark. One step of
    /// work where the tree names its instances by keys.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public (string? Parent, string Mark) LinkOf(string id)
    {
        lock (_byId)
        {
            var node = NodeOf(id);
            return (node.Parent is { } parent ? IdOf(parent) : null, node.Mark);
        }
    }

    /// <summary>
    /// Holds each instance a run's records link - each id, the id of the instance it stands in (null at the run's top) and
    /// its own mark (<see cref="LinkOf"/>) - in any order: each read once, up from it to the first one held, then held down
    /// again. An instance is held only where its link makes the key its record names, under an instance held: one whose link
    /// makes another key, whose mark is no mark, or that stands in an instance no record links, is held by none, and every
    /// question of it is refused - as is each that stands in it. A record that keeps no mark links nothing. Linear in the
    /// links. This is the one rule of which links hold, and answers the first that does not: what a file of links alone is
    /// refused by (<see cref="FlowUpdatesFile.Problem"/>), while a run's record says of each step and each redirect whether
    /// the tree reads what it names (<see cref="FlowStepRecord.Problem(FlowInstanceTree)"/>).
    /// </summary>
    /// <param name="links">Each instance's id with its link, as its record keeps it.</param>
    /// <returns>The first link met that holds nothing - one that stands in another given is met after it - with what is wrong with it, said of it as its subject; null where each holds.</returns>
    public (string Id, string Problem)? Hold(IReadOnlyList<(string Id, string? Parent, string? Mark)> links)
    {
        ArgumentNullException.ThrowIfNull(links);

        lock (_byId)
        {
            return HoldEach(links, _byId.ContainsKey, HoldLinked);
        }
    }

    /// <summary>
    /// The whole spelling of the instance whose own link is <paramref name="link"/>, where no tree of its run is held: the one
    /// climb up a run's links, which a reader of one step's own record makes (<see cref="ChildSessions"/>' sweep) - the link
    /// of each instance it stands in fetched by <paramref name="linkOf"/>, one at a time, up to the run's top, each held as it
    /// is read to make its own key (<see cref="KeyUnder"/>) and to be the record of the key asked; then held by the one rule of
    /// which links hold (<see cref="Hold"/>) and spelt (<see cref="Spelt"/>). A key is made of the key above it, so a link that
    /// makes its own key never stands in itself, nor in one that stands in it: a damaged record that does is the link the
    /// climb ends at, and each instance is climbed past once. Linear in the depth.
    /// </summary>
    /// <param name="link">The instance's own link, as its record keeps it.</param>
    /// <param name="linkOf">The link the record of a key keeps; null where none reads, or the record keeps no mark.</param>
    /// <returns>The spelling; null where a link on the way is not read, is another key's, or does not make its key, which nothing can spell.</returns>
    public static string? SpeltUp(FlowInstanceLink link, Func<string, FlowInstanceLink?> linkOf)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(linkOf);

        var links = new List<(string Id, string? Parent, string? Mark)>();

        for (var at = link; ;)
        {
            Work.Step();

            if (KeyUnder(at.Parent, at.Mark) != at.Instance)
            {
                return null;
            }

            links.Add((at.Instance, at.Parent, at.Mark));

            if (at.Parent is not { } parent)
            {
                break;
            }

            if (linkOf(parent) is not { } above || !string.Equals(above.Instance, parent, StringComparison.Ordinal))
            {
                return null;
            }

            at = above;
        }

        var tree = new FlowInstanceTree(keyed: true);

        return tree.Hold(links) is null ? tree.Spelt(link.Instance) : null;
    }

    /// <summary>
    /// The first of <paramref name="links"/> that would hold nothing beside the instances held already, with what is wrong
    /// with it: what <see cref="Hold"/> answers of them, met in its order and held to its rule, where no tree holds the
    /// others - what a change of a record of links is refused by (<see cref="FlowUpdatesChange.Problem"/>). Linear in the
    /// links, however many instances are held and however deep these stand: where one stands takes the mark above it alone.
    /// </summary>
    /// <param name="links">The links, in any order.</param>
    /// <param name="held">The own mark of the instance of an id, where a link holds it already; null where none does.</param>
    /// <returns>As <see cref="Hold"/>'s.</returns>
    public static (string Id, string Problem)? Unheld(IReadOnlyList<FlowInstanceLink> links, Func<string, string?> held)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(held);

        var marks = new Dictionary<string, string>(StringComparer.Ordinal);

        return HoldEach([.. links.Select(link => (link.Instance, link.Parent, (string?)link.Mark))], id => MarkOf(id) is not null, Held);

        string? MarkOf(string id) => marks.GetValueOrDefault(id) ?? held(id);

        string? Held(string id, string? parent, string mark)
        {
            if (FlowInstanceLink.ProblemUnder(id, parent, mark, parent is null ? null : MarkOf(parent)) is { } wrong)
            {
                return wrong;
            }

            marks.Add(id, mark);
            return null;
        }
    }

    /// <summary>
    /// Holds each of <paramref name="links"/> that keeps a mark and is not held, what it stands in before it: read once, up
    /// from it to the first one held, then held down again - the one order <see cref="Hold"/> and <see cref="Unheld"/> meet
    /// links in.
    /// </summary>
    /// <param name="links">The links, in any order.</param>
    /// <param name="held">Whether an instance is held.</param>
    /// <param name="hold">Holds one by its id, the id of the instance it stands in and its mark; or says what is wrong with its link.</param>
    /// <returns>The first that <paramref name="hold"/> did not hold, with what it said.</returns>
    private static (string Id, string Problem)? HoldEach(
        IReadOnlyList<(string Id, string? Parent, string? Mark)> links,
        Func<string, bool> held,
        Func<string, string?, string, string?> hold)
    {
        var unheld = new Dictionary<string, (string? Parent, string Mark)>(StringComparer.Ordinal);

        foreach (var (id, parent, mark) in links)
        {
            if (mark is not null)
            {
                unheld.TryAdd(id, (parent, mark));
            }
        }

        var up = new Stack<(string Id, string? Parent, string Mark)>();
        (string Id, string Problem)? first = null;

        foreach (var (id, _, _) in links)
        {
            var at = id;

            // Each link leaves the unheld as it is read, so a cycle a damaged record could make is read once.
            while (at is not null && !held(at) && unheld.Remove(at, out var link))
            {
                Work.Step();
                up.Push((at, link.Parent, link.Mark));
                at = link.Parent;
            }

            while (up.TryPop(out var next))
            {
                if (hold(next.Id, next.Parent, next.Mark) is { } wrong)
                {
                    first ??= (next.Id, wrong);
                }
            }
        }

        return first;
    }

    /// <summary>
    /// Holds the instance <paramref name="id"/> by its link, where the link makes that key under an instance held: a
    /// member's mark its name with its visit from the second, an iteration's <c>#n</c> or an item's <c>[n]</c> under a
    /// loop's own visit, each spelt as <see cref="MarkOf"/> spells it. Called under the tree's lock.
    /// </summary>
    /// <returns>What is wrong with the link, said of it as its subject (<see cref="FlowInstanceLink.ProblemUnder"/>); null where it holds.</returns>
    private string? HoldLinked(string id, string? parent, string mark)
    {
        var above = parent is null ? null : _byId.GetValueOrDefault(parent);

        if (FlowInstanceLink.ProblemUnder(id, parent, mark, above?.Mark) is { } wrong)
        {
            return wrong;
        }

        var opens = FlowInstanceLink.Opens(mark);
        var (name, visit, iteration, item) = FlowInstanceId.MarksOf(opens ? $"a{mark}" : mark);
        var (kind, count) = iteration is { } counted ? (Kind.Iteration, (int?)counted) : item is { } index ? (Kind.Item, index) : (Kind.Member, null);

        if (opens)
        {
            (name, visit) = (above!.Name, above.Visit);
        }

        _ = Made(above, kind, name, visit, count);
        return null;
    }

    /// <summary>The instances the tree holds whose ids are known, by id: every one of a keyed tree, and each spelling read or said.</summary>
    private readonly Dictionary<string, Node> _byId = new(StringComparer.Ordinal);

    /// <summary>The members of the run's top, by their own mark.</summary>
    private readonly Dictionary<string, Node> _top = new(StringComparer.Ordinal);

    /// <summary>What every lineage of a step outside every item stands under (<see cref="LineageOf"/>).</summary>
    private readonly Lineage _topLineage = new();

    /// <summary>Whether the instances this tree makes are named by keys, rather than spelt.</summary>
    public bool Keyed { get; } = keyed;

    /// <summary>
    /// The id of visit <paramref name="visit"/> of the member <paramref name="name"/> of the scope <paramref name="scope"/>,
    /// held from now on: <c>fix</c>, <c>fix+2</c> spelt under the scope's spelling.
    /// </summary>
    /// <param name="scope">The id of the scope's instance; null or empty for the run's top.</param>
    /// <param name="name">The name the scope holds the member under.</param>
    /// <param name="visit">The visit, from 1.</param>
    public string Member(string? scope, string name, int visit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(visit, 1);

        lock (_byId)
        {
            return IdOf(Made(string.IsNullOrEmpty(scope) ? null : NodeOf(scope), Kind.Member, name, visit, null));
        }
    }

    /// <summary>The id of iteration <paramref name="iteration"/> of a <c>repeat</c>'s own visit <paramref name="loop"/>, held from now on: <c>rounds+2#1</c> spelt.</summary>
    /// <param name="loop">The id of the loop's visit.</param>
    /// <param name="iteration">The iteration, from 1.</param>
    public string IterationAt(string loop, int iteration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iteration, 1);
        return Opened(loop, Kind.Iteration, iteration);
    }

    /// <summary>The id of the item at <paramref name="index"/> of a <c>forEach</c>'s own visit <paramref name="loop"/>, held from now on: <c>items+2[0]</c> spelt.</summary>
    /// <param name="loop">The id of the loop's visit.</param>
    /// <param name="index">The item's index, from 0.</param>
    public string ItemAt(string loop, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return Opened(loop, Kind.Item, index);
    }

    /// <summary>
    /// The id the tree names the instance <paramref name="spelt"/> spells by - the one reading of a spelling a person, a
    /// caller or an agent gives back as an instance it was shown (<see cref="Spelt"/>), which makes nothing: the spelling
    /// itself where the tree spells its instances, whose ids are their spellings; else the key of the instance it holds by
    /// that spelling, read segment by segment from the run's top, each held already. Null where <paramref name="spelt"/> is
    /// no well-formed spelling (<see cref="FlowInstanceId.Problem"/>) - as no key is, whose mark no step's name begins with -
    /// and where a keyed tree holds no instance by it.
    /// Whether the run holds the instance is its records' to say. Linear in the spelling.
    /// </summary>
    /// <param name="spelt">What may be an instance's whole spelling.</param>
    public string? Find(string spelt)
    {
        ArgumentNullException.ThrowIfNull(spelt);

        if (FlowInstanceId.Problem(spelt) is not null)
        {
            return null;
        }

        if (!Keyed)
        {
            return spelt;
        }

        lock (_byId)
        {
            Node? at = null;

            foreach (var (kind, name, visit, count) in InstancesIn(spelt))
            {
                if ((at = HeldUnder(at, MarkOf(kind, name, visit, count))) is null)
                {
                    return null;
                }
            }

            return IdOf(at!);
        }
    }

    /// <summary>
    /// Each instance a well-formed spelling names, from the run's top down, as its own mark is made of it (<see cref="MarkOf"/>):
    /// for each segment, its member, then its item or its iteration where it says one. The one reading of a spelling into
    /// instances, which <see cref="Find"/> walks those the tree holds by, <see cref="IdFor"/> makes a key of and
    /// <see cref="Read"/> makes the tree's own of, so no two of them read one spelling as two instances. Read as it is
    /// walked, a segment at a time.
    /// </summary>
    /// <param name="spelt">A well-formed spelling (<see cref="FlowInstanceId.Problem"/>).</param>
    private static IEnumerable<(Kind Kind, string Name, int Visit, int? Count)> InstancesIn(string spelt)
    {
        foreach (var segment in spelt.Split('.'))
        {
            var (name, visit, iteration, item) = FlowInstanceId.MarksOf(segment);
            yield return (Kind.Member, name, visit, null);

            if ((iteration ?? item) is { } count)
            {
                yield return (iteration is null ? Kind.Item : Kind.Iteration, name, visit, count);
            }
        }
    }

    /// <summary>The instance held under <paramref name="parent"/> - the run's top where null - by its own mark; null where none is. Called under the tree's lock.</summary>
    private Node? HeldUnder(Node? parent, string mark)
    {
        Work.Step();
        return (parent is null ? _top : parent.Children)?.GetValueOrDefault(mark);
    }

    /// <summary>
    /// The id this tree names the instance <paramref name="spelt"/> spells by, whether it holds it yet or not: what
    /// <see cref="Find"/> reads the spelling to once the tree holds it, and the same before - a keyed tree's key, made
    /// segment by segment from the run's top as the tree makes one (<see cref="KeyUnder"/>); a spelling tree's, the spelling
    /// itself, for a well-formed spelling is the one spelling of its instance. It reads nothing the tree holds, so it reads a
    /// spelling the same however the run grows: what a reader keeps a spelling by, to find it by the ids of the work it may
    /// name (<see cref="WorkIdsOf"/>). Null where <paramref name="spelt"/> is no well-formed spelling
    /// (<see cref="FlowInstanceId.Problem"/>). Linear in the spelling.
    /// </summary>
    /// <param name="spelt">What may be an instance's whole spelling.</param>
    public string? IdFor(string spelt)
    {
        ArgumentNullException.ThrowIfNull(spelt);

        if (FlowInstanceId.Problem(spelt) is not null)
        {
            return null;
        }

        if (!Keyed)
        {
            return spelt;
        }

        string? key = null;

        foreach (var (kind, name, visit, count) in InstancesIn(spelt))
        {
            Work.Step();
            key = KeyUnder(key, MarkOf(kind, name, visit, count));
        }

        return key;
    }

    /// <summary>
    /// The id this tree names the work item's own instance <paramref name="spelt"/> spells by, whether it holds it yet or not
    /// (<see cref="IdFor"/>): where <paramref name="spelt"/> is a well-formed spelling whose last instance is an item of a
    /// <c>forEach</c> - <c>items[0]</c>, <c>round#2.items[1]</c> - and null for any other text, a step's or an iteration's
    /// spelling among them. What a text spelled like a work item names (<c>FlowCoordinator.KeyNamedBy</c>). Linear in the
    /// spelling.
    /// </summary>
    /// <param name="spelt">What may be a work item's whole spelling.</param>
    public string? ItemIdFor(string spelt)
    {
        ArgumentNullException.ThrowIfNull(spelt);

        return FlowInstanceId.Problem(spelt) is null && InstancesIn(spelt).Last().Kind == Kind.Item ? IdFor(spelt) : null;
    }

    /// <summary>
    /// The ids of the work of <paramref name="id"/>: the instance's own, then each instance it stands in out to the run's top
    /// - a block's visit, a loop's iteration or item, and the loop's own visit that holds them, whose work is that of each of
    /// its iterations or items - so what names an instance's work by a spelling
    /// (<see cref="IdFor"/>) is found by these ids, never by asking of every spelling whether it names the work. One step for
    /// each, and of a spelling tree, whose ids are spellings, each made once (<see cref="IdOf"/>).
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public IReadOnlyList<string> WorkIdsOf(string id)
    {
        lock (_byId)
        {
            var work = new List<string>();

            for (Node? at = NodeOf(id); at is not null; at = at.Parent)
            {
                Work.Step();
                work.Add(IdOf(at));
            }

            return work;
        }
    }

    /// <summary>
    /// Whether <paramref name="id"/> names an instance this tree can read: one it holds, or - where it spells its instances
    /// - a well-formed spelling (<see cref="FlowInstanceId.Problem"/>). What a reader of a run's records asks of an id they
    /// name before asking where it stands, for every other question refuses an id the tree cannot read.
    /// </summary>
    /// <param name="id">An id, as a run's records name it.</param>
    public bool Reads(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        lock (_byId)
        {
            return _byId.ContainsKey(id) || (!Keyed && !FlowInstanceId.IsKey(id) && FlowInstanceId.Problem(id) is null);
        }
    }

    /// <summary>
    /// Which visit of its step <paramref name="id"/> is: a member's own, from 1; an iteration's or an item's loop's, whose
    /// visit holds it.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public int VisitOf(string id) => Held(id).Visit;

    /// <summary>
    /// Where <paramref name="id"/> stands among the instances made beside it: the number its own mark counts - an
    /// iteration's, from 1, an item's, from 0, and any other's visit, from 1 - then the mark itself, for two that count
    /// alike. The order a run makes one step's visits, one loop's iterations and one list's items in, which no order of
    /// their ids gives: a key's text stands in none of the run's, and a spelling's puts the tenth before the second.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public (int Number, string Mark) PlaceOf(string id)
    {
        var node = Held(id);
        return (node.Count ?? node.Visit, node.Mark);
    }

    /// <summary>
    /// What <paramref name="id"/> is as a member of its scope: the scope's id - empty at the top - and the name and the visit
    /// it is held under; an iteration's or an item's are its loop's visit's.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public (string Scope, string Name, int Visit) MemberOf(string id)
    {
        lock (_byId)
        {
            var node = NodeOf(id);
            return (ScopeOf(node) is { } scope ? IdOf(scope) : string.Empty, node.Name, node.Visit);
        }
    }

    /// <summary>
    /// The id of the first visit of the member <paramref name="name"/> beside <paramref name="of"/>, in the scope it is held
    /// in - as a handler is its source's sibling - held from now on.
    /// </summary>
    /// <param name="of">An instance's id.</param>
    /// <param name="name">The name of the member beside it.</param>
    public string SiblingOf(string of, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        lock (_byId)
        {
            return IdOf(Made(ScopeOf(NodeOf(of)), Kind.Member, name, 1, null));
        }
    }

    /// <summary>
    /// The id of visit <paramref name="visit"/> of the member whose first visit is <paramref name="first"/>: that id itself
    /// for the first, and the member's visit beside it in its scope from the second - held from now on.
    /// </summary>
    /// <param name="first">The id of the member's first visit.</param>
    /// <param name="visit">The visit, from 1.</param>
    public string OfVisit(string first, int visit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(visit, 1);

        lock (_byId)
        {
            var node = NodeOf(first);
            return visit == 1 ? IdOf(node) : IdOf(Made(node.Parent, Kind.Member, node.Name, visit, null));
        }
    }

    /// <summary>
    /// The item's instance <paramref name="id"/> is a step of, or is: the nearest item of a <c>forEach</c> it stands in, at
    /// any depth, or itself where it is one; null where no <c>forEach</c> holds it.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public string? ItemOrNone(string id)
    {
        lock (_byId)
        {
            return NodeOf(id).Item is { } item ? IdOf(item) : null;
        }
    }

    /// <summary>The loop's own visit <paramref name="id"/> is an iteration or an item of; null where it is a member.</summary>
    /// <param name="id">An instance's id.</param>
    public string? LoopOf(string id)
    {
        lock (_byId)
        {
            return NodeOf(id) is { Kind: not Kind.Member } node ? IdOf(node.Parent!) : null;
        }
    }

    /// <summary>
    /// The id of the scope the scope <paramref name="scope"/> - a block's visit, a loop's iteration or item - stands in: the
    /// scope of its own visit's, or of its loop's own visit's; the empty string, the run's top, where it stands at the top.
    /// One step out, never a walk.
    /// </summary>
    /// <param name="scope">A scope's id, not the top's.</param>
    public string ScopeAround(string scope)
    {
        lock (_byId)
        {
            return ScopeOf(NodeOf(scope)) is { } around ? IdOf(around) : string.Empty;
        }
    }

    /// <summary>The iteration of a <c>repeat</c> <paramref name="id"/> is; null where it is none.</summary>
    /// <param name="id">An instance's id.</param>
    public int? IterationOf(string id) => Held(id) is { Kind: Kind.Iteration } node ? node.Count : null;

    /// <summary>
    /// The id of iteration <paramref name="iteration"/> of the <c>repeat</c>'s visit <paramref name="id"/> is an iteration
    /// of - or is, where it is the loop's visit itself - held from now on.
    /// </summary>
    /// <param name="id">An iteration's id, or its loop's visit's.</param>
    /// <param name="iteration">The iteration, from 1.</param>
    public string WithIteration(string id, int iteration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iteration, 1);

        lock (_byId)
        {
            var node = NodeOf(id);
            return IdOf(Made(node.Kind == Kind.Member ? node : node.Parent, Kind.Iteration, node.Name, node.Visit, iteration));
        }
    }

    /// <summary>
    /// Whether <paramref name="id"/> is a later visit of the member <paramref name="earlier"/> is a visit of: both members
    /// of the same scope under the same name, its visit counted higher - never an iteration or an item, on either side.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    /// <param name="earlier">Another.</param>
    public bool IsLaterVisit(string id, string earlier)
    {
        lock (_byId)
        {
            var one = NodeOf(id);
            var other = NodeOf(earlier);

            return one.Kind == Kind.Member
                && other.Kind == Kind.Member
                && one.Parent == other.Parent
                && string.Equals(one.Name, other.Name, StringComparison.Ordinal)
                && one.Visit > other.Visit;
        }
    }

    /// <summary>
    /// Whether two instances are visits of one step of one work item: they stand in the same item, or in none, and from
    /// there down are held under the same names - each visit and each iteration below the item set aside, for an iteration
    /// or a visit outside it may hold another item at the same place.
    /// </summary>
    /// <param name="one">An instance's id.</param>
    /// <param name="other">Another.</param>
    public bool SameStep(string one, string other) => ReferenceEquals(StepVisitedBy(one), StepVisitedBy(other));

    /// <summary>
    /// The step of a work item <paramref name="id"/> is a visit of, as <see cref="SameStep"/> tells one from another: one
    /// object for every visit of it, told apart by reference, so a reader of many instances gathers each step's visits by it
    /// and never asks of every two.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public object StepVisitedBy(string id)
    {
        lock (_byId)
        {
            return LineageOf(NodeOf(id));
        }
    }

    /// <summary>
    /// What each instance around <paramref name="instances"/> holds of them, by its id - empty for the run's top: those of
    /// them that stand directly in it, and the instances directly in it that others of them stand in, each once, in the order
    /// met. Read up from each to the first instance met before, so each link is read once, however deep they stand.
    /// </summary>
    /// <param name="instances">The instances' ids.</param>
    public ILookup<string, string> HeldAround(IEnumerable<string> instances)
    {
        ArgumentNullException.ThrowIfNull(instances);

        lock (_byId)
        {
            var met = new HashSet<Node>(ReferenceEqualityComparer.Instance);
            var links = new List<(string Around, string Held)>();

            foreach (var instance in instances)
            {
                for (var at = NodeOf(instance); at is not null && met.Add(at); at = at.Parent)
                {
                    Work.Step();
                    links.Add((at.Parent is { } around ? IdOf(around) : string.Empty, IdOf(at)));
                }
            }

            return links.ToLookup(link => link.Around, link => link.Held, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// How two instances are ordered by the group instances around them, segment by segment from the run's top: at the
    /// first segment they stand in apart, <paramref name="earlier"/> comes first where its visit, then its iteration, is the
    /// lower - every step of that group instance ended before the other's began - and never where its item is another of
    /// the same <c>forEach</c>, which runs beside it; two visits of one step are ordered by their visits alike. Null where
    /// that segment is two members of one scope by other names, which only their declarations can order
    /// (<see cref="FlowGraph.WaitsOn"/>); false where one stands in the other or both are one. Linear in their depth.
    /// </summary>
    /// <param name="earlier">An instance's id.</param>
    /// <param name="later">Another.</param>
    public bool? Precedes(string earlier, string later)
    {
        lock (_byId)
        {
            var one = NodeOf(earlier);
            var other = NodeOf(later);

            // Up from each to the segment both reach, then up both alike to the first segment they stand in apart.
            for (; one.Segments > other.Segments; one = ScopeOf(one)!)
            {
                Work.Step();
            }

            for (; other.Segments > one.Segments; other = ScopeOf(other)!)
            {
                Work.Step();
            }

            if (one == other)
            {
                return false;
            }

            while (ScopeOf(one) != ScopeOf(other))
            {
                Work.Step();
                one = ScopeOf(one)!;
                other = ScopeOf(other)!;
            }

            if (!string.Equals(one.Name, other.Name, StringComparison.Ordinal))
            {
                return null;
            }

            if (one.Visit != other.Visit)
            {
                return one.Visit < other.Visit;
            }

            var iteration = one.Kind == Kind.Iteration ? one.Count : null;
            var otherIteration = other.Kind == Kind.Iteration ? other.Count : null;

            // A loop's visit beside an iteration of it, or two iterations, by the iteration; two items of it never.
            return iteration != otherIteration && iteration < otherIteration;
        }
    }

    /// <summary>
    /// The path of the declaration <paramref name="id"/> is an instance of: the name of each segment it stands in, from the
    /// run's top, its marks gone - <c>rounds.items.fix</c> of <c>rounds#2.items[0].fix+2</c>. Made now, linear in its depth.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public string PathOf(string id)
    {
        lock (_byId)
        {
            var node = NodeOf(id);
            var length = -1;

            for (var at = node; at is not null; at = ScopeOf(at))
            {
                Work.Step();
                length += at.Name.Length + 1;
            }

            return Work.Text(string.Create(length, node, static (span, from) =>
            {
                var end = span.Length;

                for (var at = from; at is not null; at = ScopeOf(at))
                {
                    end -= at.Name.Length;
                    at.Name.AsSpan().CopyTo(span[end..]);

                    if (end > 0)
                    {
                        span[--end] = '.';
                    }
                }
            }));
        }
    }

    /// <summary>
    /// The whole spelling of <paramref name="id"/>, as an earlier release named it and every message says it
    /// (<see cref="FlowInstanceId"/>): each member's name with its visit from the second, an iteration's <c>#n</c> and an
    /// item's <c>[n]</c> after its loop's visit, the segments joined by <c>.</c> - the id itself where the tree spells its
    /// instances, and else made now, linear in its depth.
    /// </summary>
    /// <param name="id">An instance's id.</param>
    public string Spelt(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (!Keyed && !FlowInstanceId.IsKey(id))
        {
            return id;
        }

        lock (_byId)
        {
            return SpellingOf(NodeOf(id));
        }
    }

    /// <summary>
    /// <paramref name="id"/> as a person reads it where a run's records may name what the tree cannot read: its whole
    /// spelling (<see cref="Spelt"/>) where the tree reads it (<see cref="Reads"/>), and else the id as the record names it
    /// - a damaged record's, which a refusal names to say what is wrong, and nothing else can spell.
    /// </summary>
    /// <param name="id">An id, as a run's records name it.</param>
    public string Said(string id)
        => Reads(id) ? Spelt(id) : id;

    /// <summary>The instance <paramref name="id"/> names, read under the tree's lock.</summary>
    private Node Held(string id)
    {
        lock (_byId)
        {
            return NodeOf(id);
        }
    }

    /// <summary>An iteration or an item opened of the loop's visit <paramref name="loop"/>.</summary>
    private string Opened(string loop, Kind kind, int count)
    {
        lock (_byId)
        {
            var node = NodeOf(loop);
            return IdOf(Made(node, kind, node.Name, node.Visit, count));
        }
    }

    /// <summary>
    /// The instance <paramref name="id"/> names: one the tree holds by it; else, where the tree spells its instances and
    /// <paramref name="id"/> is spelt, the one its spelling reads (<see cref="Read"/>), held by it from now on. Anything
    /// else - a key a spelling tree is asked of, a spelling a keyed tree is asked of, a key a keyed tree does not hold -
    /// names nothing the tree can read, and is refused. Called under the tree's lock.
    /// </summary>
    private Node NodeOf(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        if (_byId.TryGetValue(id, out var held))
        {
            return held;
        }

        if (Keyed || FlowInstanceId.IsKey(id))
        {
            throw new InvalidOperationException(Keyed == FlowInstanceId.IsKey(id)
                ? $"'{id}' names no instance this run holds."
                : $"'{id}' is not named as this run names its instances: {(Keyed ? "by keys" : "spelt")}.");
        }

        var node = Read(id);
        node.Id = id;
        _byId.Add(id, node);
        return node;
    }

    /// <summary>
    /// The instance the well-formed spelling <paramref name="spelt"/> names, segment by segment from the run's top - each
    /// member under its scope by its own mark, an iteration or an item under its loop's visit - each made where the tree
    /// does not hold it yet: linear in the spelling, nothing of it cut out but each segment once. Called under the tree's
    /// lock.
    /// </summary>
    private Node Read(string spelt)
    {
        Node? at = null;

        foreach (var (kind, name, visit, count) in InstancesIn(spelt))
        {
            at = Made(at, kind, name, visit, count);
        }

        return at!;
    }

    /// <summary>
    /// The instance of <paramref name="kind"/> under <paramref name="parent"/> by its own mark: the one the tree holds there,
    /// else made and held - a keyed tree's named by the key of its parent's and its mark, a spelling tree's spelt only when
    /// something asks (<see cref="IdOf"/>). Called under the tree's lock.
    /// </summary>
    private Node Made(Node? parent, Kind kind, string name, int visit, int? count)
    {
        Work.Step();

        var mark = MarkOf(kind, name, visit, count);
        var beside = parent is null ? _top : parent.Children ??= new(StringComparer.Ordinal);

        if (beside.TryGetValue(mark, out var held))
        {
            return held;
        }

        var made = new Node(parent, kind, name, visit, count, mark);
        beside.Add(mark, made);

        if (Keyed)
        {
            made.Id = KeyUnder(parent?.Id, mark);
            _byId.Add(made.Id, made);
        }

        return made;
    }

    /// <summary>
    /// The key of the instance held by its own <paramref name="mark"/> under the one keyed <paramref name="parent"/> - the
    /// run's top where null: the one rule a key is made by (<see cref="FlowInstanceId.KeyOf"/>), which every release reads.
    /// </summary>
    /// <param name="parent">The key of the instance it stands in; null at the run's top.</param>
    /// <param name="mark">Its own mark.</param>
    internal static string KeyUnder(string? parent, string mark) => FlowInstanceId.KeyOf($"{parent}/{mark}");

    /// <summary>The id of <paramref name="node"/>: a keyed tree's key; a spelling tree's spelling, made the first time it is asked and held by it from then on. Called under the tree's lock.</summary>
    private string IdOf(Node node)
    {
        if (node.Id is null)
        {
            node.Id = SpellingOf(node);
            _byId.Add(node.Id, node);
        }

        return node.Id;
    }

    /// <summary>
    /// The whole spelling of <paramref name="node"/>: its id where the tree spells its instances and has made it, and else
    /// each own mark from the run's top, a member's after a <c>.</c> where it stands in another - linear in its depth.
    /// </summary>
    private string SpellingOf(Node node)
    {
        if (!Keyed && node.Id is { } spelt)
        {
            return spelt;
        }

        var length = 0;

        for (var at = node; at is not null; at = at.Parent)
        {
            Work.Step();
            length += at.Mark.Length + (at.Kind == Kind.Member && at.Parent is not null ? 1 : 0);
        }

        return Work.Text(string.Create(length, node, static (span, from) =>
        {
            var end = span.Length;

            for (var at = from; at is not null; at = at.Parent)
            {
                end -= at.Mark.Length;
                at.Mark.AsSpan().CopyTo(span[end..]);

                if (at.Kind == Kind.Member && at.Parent is not null)
                {
                    span[--end] = '.';
                }
            }
        }));
    }

    /// <summary>
    /// The scope the segment of <paramref name="node"/> stands in: a member's parent; an iteration's or an item's loop's
    /// visit's parent, for the two are one segment. Null at the top.
    /// </summary>
    private static Node? ScopeOf(Node node) => node.Kind == Kind.Member ? node.Parent : node.Parent!.Parent;

    /// <summary>
    /// What <see cref="SameStep"/> compares of <paramref name="node"/>, by reference: an item's own; a member's, its name
    /// under its parent's - each visit set aside; an iteration's, its loop's visit's. Read once for each instance and kept:
    /// up from it to the nearest instance whose lineage is kept, then down again, so however many ask, each instance is read
    /// once. Called under the tree's lock.
    /// </summary>
    private Lineage LineageOf(Node node)
    {
        var unread = new Stack<Node>();

        for (var at = node; at is not null && at.Lineage is null; at = at.Parent)
        {
            Work.Step();
            unread.Push(at);
        }

        while (unread.TryPop(out var at))
        {
            at.Lineage = at.Kind switch
            {
                Kind.Item => new Lineage(),
                Kind.Iteration => at.Parent!.Lineage!,
                _ => (at.Parent?.Lineage ?? _topLineage).Under(at.Name),
            };
        }

        return node.Lineage!;
    }

    /// <summary>
    /// One instance's own mark, as an earlier release spelt it in its id - the one spelling of each: a member's name, with
    /// <c>+n</c> after it from its second visit; an iteration's <c>#n</c>; an item's <c>[n]</c>.
    /// </summary>
    private static string MarkOf(Kind kind, string name, int visit, int? count) => kind switch
    {
        Kind.Iteration => $"#{count!.Value.ToString(CultureInfo.InvariantCulture)}",
        Kind.Item => $"[{count!.Value.ToString(CultureInfo.InvariantCulture)}]",
        _ => visit == 1 ? name : $"{name}+{visit.ToString(CultureInfo.InvariantCulture)}",
    };

    /// <summary>The three kinds of instance a tree holds.</summary>
    private enum Kind
    {
        /// <summary>A member of a scope, held under a name and a visit.</summary>
        Member,

        /// <summary>An iteration of a <c>repeat</c>'s visit.</summary>
        Iteration,

        /// <summary>An item of a <c>forEach</c>'s visit.</summary>
        Item,
    }

    /// <summary>
    /// What steps of one work item share at one place below it, held once: an item's own, and under each a lineage for each
    /// name held there - compared by reference, so <see cref="SameStep"/> reads no text.
    /// </summary>
    private sealed class Lineage
    {
        /// <summary>The lineages under this one, by name.</summary>
        private Dictionary<string, Lineage>? _under;

        /// <summary>The lineage of a member named <paramref name="name"/> under this one, made the first time it is asked.</summary>
        public Lineage Under(string name)
        {
            _under ??= new(StringComparer.Ordinal);

            if (!_under.TryGetValue(name, out var under))
            {
                under = new Lineage();
                _under.Add(name, under);
            }

            return under;
        }
    }

    /// <summary>One instance the tree holds: its link and its own mark, with what is read of it once.</summary>
    private sealed class Node(Node? parent, Kind kind, string name, int visit, int? count, string mark)
    {
        /// <summary>The nearest item it stands in, where one holds it: its parent's own, or the one its parent stands in.</summary>
        private readonly Node? _itemAround = parent is { Kind: Kind.Item } ? parent : parent?._itemAround;

        /// <summary>Its id: a keyed tree's key, made with it; a spelling tree's spelling, once read or asked; null until then.</summary>
        public string? Id { get; set; }

        /// <summary>The instance it stands in: a member's scope's, an iteration's or an item's loop's visit; null at the top.</summary>
        public Node? Parent { get; } = parent;

        /// <summary>Which of the three kinds it is.</summary>
        public Kind Kind { get; } = kind;

        /// <summary>The name it is held under: a member's own, an iteration's or an item's loop's.</summary>
        public string Name { get; } = name;

        /// <summary>Its visit, from 1: a member's own, an iteration's or an item's loop's.</summary>
        public int Visit { get; } = visit;

        /// <summary>An iteration's count, from 1, or an item's index, from 0; null for a member.</summary>
        public int? Count { get; } = count;

        /// <summary>Its own mark as an earlier release spelt it (<see cref="MarkOf"/>).</summary>
        public string Mark { get; } = mark;

        /// <summary>How many segments its spelling has: its scope's and its own.</summary>
        public int Segments { get; } = 1 + ((kind == Kind.Member ? parent : parent!.Parent)?.Segments ?? 0);

        /// <summary>The instances that stand in it, by their own mark; null until one does.</summary>
        public Dictionary<string, Node>? Children { get; set; }

        /// <summary>The nearest item it stands in, or itself where it is one; null where no <c>forEach</c> holds it.</summary>
        public Node? Item => Kind == Kind.Item ? this : _itemAround;

        /// <summary>What <see cref="SameStep"/> compares of it, once read (<see cref="LineageOf"/>); null until then.</summary>
        public Lineage? Lineage { get; set; }
    }
}

/// <summary>
/// One instance's link, as a record of a run this build began keeps it beside the ids it names where no step record of the
/// instance need stand beside it - <c>updates.jsonl</c>'s (<see cref="FlowUpdatesFile.Links"/>), whose entries may name an
/// iteration or a round an update added before it opened, and an owed redirect's (<see cref="FlowRedirectRecord.Links"/>),
/// which resets a step not drawn yet: its key, the key of the instance it stands in - null at the
/// run's top - and its own mark (<see cref="FlowInstanceTree.LinkOf"/>), which a reader holds as it holds the step
/// records' links (<see cref="FlowInstanceTree.Of"/>).
/// </summary>
/// <param name="Instance">The instance's key.</param>
/// <param name="Parent">The key of the instance it stands in; null at the run's top.</param>
/// <param name="Mark">Its own mark: a member's name with its visit from the second, an iteration's <c>#n</c>, an item's <c>[n]</c>.</param>
public sealed record FlowInstanceLink(string Instance, string? Parent, string Mark) : IRecordEntry
{
    /// <summary>A record links an instance once, under its key.</summary>
    string IRecordEntry.Id => Instance;

    /// <summary>
    /// What is wrong with the link a record of <paramref name="instance"/> keeps - <paramref name="parent"/> and
    /// <paramref name="mark"/>, the mark null where it keeps none - said of the record as its subject; null when nothing
    /// is: a key's record keeps a link and only a key's does, the instance it stands in is a key, and its mark is one
    /// instance's own - a member's name with its visit from the second, or an iteration's <c>#n</c> or an item's <c>[n]</c>
    /// alone. The one rule of a link's shape, which a record alone can be held to, a step's, an owed redirect's and
    /// <c>updates.jsonl</c>'s alike; whether it makes the key it is of, under an instance held, is told where those around
    /// it are (<see cref="ProblemUnder"/>).
    /// </summary>
    /// <param name="instance">The id the record names.</param>
    /// <param name="parent">The key of the instance it stands in, as the record keeps it.</param>
    /// <param name="mark">Its own mark, as the record keeps it; null where it keeps none.</param>
    public static string? Problem(string instance, string? parent, string? mark)
        => FlowInstanceId.IsKey(instance) != (mark is not null) ? (mark is null ? "its id is a key, and it keeps no link to the instance it stands in" : "it keeps a link to the instance it stands in, and only a key's record does")
            : parent is not null && !FlowInstanceId.IsKey(parent) ? $"it stands in '{parent}', which is not an instance's key"
            : mark is not null && !IsMark(mark) ? $"'{mark}' is not an instance's own mark"
            : null;

    /// <summary>
    /// What is wrong with a link where it stands, said of it as its subject; null where it holds its instance: its shape
    /// (<see cref="Problem"/>), then that what it stands in is held, is a loop's visit where its mark is an iteration's or an
    /// item's, and makes with its mark the key it is of. The one rule of which links hold, whoever holds those around it
    /// (<see cref="FlowInstanceTree.Hold"/>, <see cref="FlowInstanceTree.Unheld"/>).
    /// </summary>
    /// <param name="instance">The id the record names.</param>
    /// <param name="parent">The key of the instance it stands in, as the record keeps it; null at the run's top.</param>
    /// <param name="mark">Its own mark.</param>
    /// <param name="above">The own mark of the instance it stands in; null at the run's top, and where no link holds that one.</param>
    public static string? ProblemUnder(string instance, string? parent, string mark, string? above)
        => Problem(instance, parent, mark) is { } shape ? shape
            : parent is not null && above is null ? $"it stands in '{parent}', which no link holds"
            : Opens(mark) && (above is null || Opens(above)) ? $"'{mark}' is an iteration's or an item's, and it stands in no loop's visit"
            : FlowInstanceTree.KeyUnder(parent, mark) != instance ? "its parent and its mark make another key"
            : null;

    /// <summary>Whether <paramref name="mark"/>, an instance's own, is an iteration's or an item's, which a loop's visit opens, and no member's.</summary>
    /// <param name="mark">The mark.</param>
    public static bool Opens(string mark) => mark[0] is '#' or '[';

    /// <summary>Whether <paramref name="mark"/> is one instance's own mark, spelt the one way it is written.</summary>
    private static bool IsMark(string mark)
        => mark.LastIndexOfAny(['.', '#', '[']) is var at
            && (at == 0 && mark[0] != '.' ? FlowInstanceId.Problem($"a{mark}") is null : at < 0 && FlowInstanceId.Problem(mark) is null);
}
