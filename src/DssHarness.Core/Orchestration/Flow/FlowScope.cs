using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Where the names of a workflow's steps live: how a name is looked up - among siblings, then the scopes around it
/// - which names are looked up that way and which name a sibling only, what a group's member is called from outside
/// it, where inside a group a step of a name is, how a step's name is spelt, and what a step may not be named.
/// </summary>
/// <remarks>
/// <para>
/// Pure, over the definition as it was read, and the one door every reader of a name goes through: the validator's
/// reads, dependencies, handlers, redirects and shadowings, the cycle walk's edges, and the engine's later reads - an
/// expression's, a template's, a <c>resume</c>, an <c>in</c>, an <c>of</c>, an <c>others</c>, a <c>then</c> - all
/// ask here, so that one owner answers where a name is. Which visit of a step a name resolves to is the scheduler's
/// own fact, built on these rules; whether what a name finds runs before the step that reads it is the validator's.
/// </para>
/// <para>
/// The steps are one tree of placed steps (<see cref="Placed"/>, made once for a definition by <see cref="Of"/>): each
/// with the place it is declared in, its own name and its members by name, so a name is found by walking places, and a
/// step's full dotted path is made only where something says it (<see cref="Placed.Path"/>) - a refusal, an engine's
/// record. A name is looked up in a scope: the group whose members are looked at first - the reader's own group, or,
/// where a group's loop reads what its iterations produced, the group itself - the recovery's place for the recovery's
/// own steps, and none for the flow's top level. Outward from a group is the scope it sits in; outward from the recovery
/// is the flow's top level, so its steps see every step of the flow, the top level's by bare name and a member by its
/// path. Where siblings share a name - a duplicate the validator refuses - the first declared is the one a name finds.
/// A path written in the definition, or kept in a record, is read here by walking its names through the tree
/// (<see cref="Tree.At"/>), never by comparing paths.
/// </para>
/// <para>
/// The reserved names - the roots a read may start with, the engine's facts of a step, and the literals - are one
/// list, <see cref="WorkflowExpressions.ReservedNames"/>, written once there; this class owns that a step may be
/// named none of them.
/// </para>
/// </remarks>
public static class FlowScope
{
    /// <summary>
    /// The scope the recovery's own steps are declared in, and the first segment of every one of their paths
    /// (<c>recover.diagnose</c>): a reserved name, so no step of the flow can be read in its place.
    /// </summary>
    public const string Recovery = "recover";

    /// <summary>The tree of each definition read, made the first time one asks and kept while the definition is.</summary>
    private static readonly ConditionalWeakTable<WorkflowDefinition, Tree> Trees = new();

    /// <summary>
    /// The one tree of <paramref name="definition"/>'s placed steps, made once, in work linear in its steps however deep
    /// they nest: every reader of where a name is reads it.
    /// </summary>
    /// <param name="definition">The workflow, as it was read.</param>
    public static Tree Of(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Trees.GetValue(definition, static read => new Tree(read));
    }

    /// <summary>Whether <paramref name="name"/> is one a step may not have: a reserved name, read once from the one list that holds them.</summary>
    /// <param name="name">A step's name.</param>
    public static bool IsReserved(string name) => WorkflowExpressions.IsReserved(name);

    /// <summary>
    /// Whether <paramref name="name"/> is spelt as a step's name is: a lower-case letter, then lower-case letters,
    /// digits and dashes, and nothing after them - not even a line's end, which a pattern anchored with <c>$</c>
    /// would let through. A dot separates the segments of a read and of an instance id, so a name holds none.
    /// </summary>
    /// <param name="name">The name, as written.</param>
    public static bool IsWellFormedName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length > 0
            && name[0] is >= 'a' and <= 'z'
            && name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    }

    /// <summary>
    /// Whether <paramref name="name"/> is spelt as a declared input's, param's or output's name is: as a step's, with
    /// capitals allowed within - a run's inputs are a person's words, and the shipped workflow declares
    /// <c>finalTests</c>, its words the user's own. A dot still separates the segments of a read, so a name
    /// holds none.
    /// </summary>
    /// <param name="name">The name, as written.</param>
    public static bool IsWellFormedDeclaredName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length > 0
            && name[0] is >= 'a' and <= 'z'
            && name.All(character => character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');
    }

    /// <summary>The scope a step at <paramref name="path"/> sits in: its group's path, <see cref="Recovery"/> for one of the recovery's own steps, or <see langword="null"/> at the flow's top level.</summary>
    /// <param name="path">A step's path among the flow.</param>
    public static string? ScopeOf(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var dot = path.LastIndexOf('.');
        return dot < 0 ? null : path[..dot];
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a recovery's own - the flow's, a used workflow's, or a visit's in whatever scope
    /// the failure it took stands in (<c>recover</c>, <c>rounds.items.recover</c>): its last name is the reserved one
    /// (<see cref="Recovery"/>), which no step takes. The one reading of which instance is a visit of a recovery, of the
    /// engine and of every reader of its records.
    /// </summary>
    /// <param name="path">A step's path among the flow.</param>
    public static bool IsRecovery(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return path.AsSpan(path.LastIndexOf('.') + 1).SequenceEqual(Recovery);
    }

    /// <summary>
    /// What is wrong with <paramref name="place"/> as the number a run's record names a declared step by
    /// (<see cref="Tree.All"/>), as far as the record alone can tell; null where nothing is, and where the record holds none.
    /// </summary>
    /// <param name="place">The number, as the record holds it.</param>
    public static string? PlaceProblem(int? place)
        => place is < 0 ? $"its step's place is {place.Value.ToString(CultureInfo.InvariantCulture)}, and the first of a definition is 0" : null;

    /// <summary>
    /// Whether what stands in a scope runs in the always phase: the step itself says <c>always</c>, or the scope around it
    /// is one of that phase. The one line that says it, of a step's instance and of the scope a group opens alike - a scope
    /// keeps the answer of its group from the moment it is made, so no reader walks out to the top for it.
    /// </summary>
    /// <param name="step">The step, or the group whose scope is asked of.</param>
    /// <param name="around">Whether the scope it is declared in runs in the always phase.</param>
    public static bool Always(WorkflowStep step, bool around)
    {
        ArgumentNullException.ThrowIfNull(step);

        return step.Always == true || around;
    }

    /// <summary>
    /// Every declared step, placed, in declaration order - a group before its members - the flow's steps first and then
    /// the recovery's, under <see cref="Recovery"/>, and each used workflow's recovery under the step that uses it.
    /// </summary>
    /// <param name="definition">The workflow, as it was read.</param>
    public static IEnumerable<Placed> Declared(WorkflowDefinition definition) => Of(definition).Declared;

    /// <summary>
    /// How a group's own key is read - the one table of it, which the check (<see cref="WorkflowValidator"/>) and the run
    /// (<see cref="FlowCoordinator"/>, every such key through its one reader, <see cref="Scope.ReadOwnKey"/>) both read by: the
    /// scope a key is read in, which says the loop a read of <c>item</c>, <c>index</c>, <c>iteration</c> or <c>previous</c>
    /// binds and where the step names it reads are found; whether the group's members are there to be read; and, of a group
    /// that uses a workflow, whose inputs, params and texts it reads. A group's <c>forEach</c> and <c>when</c> are read in the
    /// scope that declares it, before it opens an item or an iteration of its own (<see cref="BeforeItsItems"/>); a use's
    /// <c>with</c>, and the default of each input it leaves to one, in each item, iteration or block of it as that opens
    /// (<see cref="AsEachOpens"/>); a repeat's <c>until</c>, <c>blocking</c> and <c>leftover</c> in an iteration once it
    /// has ended (<see cref="OnceItsMembersRan"/>). Each of these is the calling workflow's: it reads the world around the
    /// group. A use's declared output's <c>from</c> is not (<see cref="OnceTheUseEnds"/>): the used workflow wrote it, and it
    /// is read inside that workflow's world, its own inputs, params and texts, once its steps have run, with the use's own
    /// loop - the calling workflow's - out of its reach.
    /// </summary>
    public sealed class OwnKey
    {
        private OwnKey(bool inItsOwnScope, bool membersRan, bool inTheUsedWorkflow)
            => (InItsOwnScope, MembersRan, InTheUsedWorkflow) = (inItsOwnScope, membersRan, inTheUsedWorkflow);

        /// <summary>A group's <c>forEach</c> and <c>when</c>: read in the scope that declares it, before it opens an item or an iteration of its own.</summary>
        public static OwnKey BeforeItsItems { get; } = new(inItsOwnScope: false, membersRan: false, inTheUsedWorkflow: false);

        /// <summary>A use's <c>with</c> and the defaults of the inputs it leaves to them: read in each item, iteration or block of the use as it opens, before any member of it has run there.</summary>
        public static OwnKey AsEachOpens { get; } = new(inItsOwnScope: true, membersRan: false, inTheUsedWorkflow: false);

        /// <summary>A repeat's <c>until</c>, <c>blocking</c> and <c>leftover</c>: read in an iteration once it has ended.</summary>
        public static OwnKey OnceItsMembersRan { get; } = new(inItsOwnScope: true, membersRan: true, inTheUsedWorkflow: false);

        /// <summary>A use's declared output's <c>from</c>: read in the scope its steps ran in once they have, inside the used workflow's world.</summary>
        public static OwnKey OnceTheUseEnds { get; } = new(inItsOwnScope: true, membersRan: true, inTheUsedWorkflow: true);

        /// <summary>
        /// Whether the key is read in a scope the group opened - so the nearest loop it may bind is the group's own, and the
        /// step names it reads are found from the group's own place, its members first - rather than in the scope that declares
        /// the group, whose loop it binds and whose names it reads.
        /// </summary>
        public bool InItsOwnScope { get; }

        /// <summary>Whether the group's members have run where the key is read, so it reads them.</summary>
        public bool MembersRan { get; }

        /// <summary>
        /// Whether, of a group that uses a workflow, the key is read inside the used workflow's world - its inputs, params and
        /// texts, and no loop of the calling workflow, the use's own among them - rather than in the calling workflow's.
        /// </summary>
        public bool InTheUsedWorkflow { get; }

        /// <summary>
        /// The reading of <paramref name="key"/>, a key as a refusal spells it after its step's path
        /// (<see cref="Until"/>, <see cref="Blocking"/>, <see cref="Leftover"/>, <see cref="Fill"/>'s two, <see cref="Output"/>'s); null where it is no group's own key - a step's key read
        /// as the step runs, or a template's read, which names none.
        /// </summary>
        /// <param name="key">The key, or <see langword="null"/> for a template's read.</param>
        public static OwnKey? Of(string? key) => key switch
        {
            null => null,
            "forEach" or "when" => BeforeItsItems,
            Until or Blocking or Leftover => OnceItsMembersRan,
            _ when key.StartsWith("with.", StringComparison.Ordinal)
                || (key.StartsWith("inputs.", StringComparison.Ordinal) && key.EndsWith(".default", StringComparison.Ordinal)) => AsEachOpens,
            _ when key.StartsWith("outputs.", StringComparison.Ordinal) && key.EndsWith(".from", StringComparison.Ordinal) => OnceTheUseEnds,
            _ => null,
        };

        /// <summary>A repeat's <c>until</c>, as the check and the run both refuse it: the one spelling of it, as each beside it is of its key.</summary>
        public const string Until = "repeat.until";

        /// <summary>A repeat's <c>blocking</c>.</summary>
        public const string Blocking = "repeat.blocking";

        /// <summary>A repeat's <c>leftover</c>.</summary>
        public const string Leftover = "repeat.leftover";

        /// <summary>The <c>from</c> of the output <paramref name="output"/> a used workflow declares.</summary>
        /// <param name="output">The output's name.</param>
        public static string Output(string output) => $"outputs.{output}.from";

        /// <summary>
        /// The key a use's value for the input <paramref name="input"/> is said under, after the use's path, as the workflow
        /// that wrote the value wrote it: <c>with.&lt;name&gt;</c> where the use's with gives it, <c>inputs.&lt;name&gt;.default</c>
        /// where the input's default stands for it. The one spelling of it, which the check and the run both refuse by.
        /// </summary>
        /// <param name="input">The input's name.</param>
        /// <param name="given">Whether the use's with gives the value.</param>
        public static string Fill(string input, bool given) => given ? $"with.{input}" : $"inputs.{input}.default";
    }

    /// <summary>
    /// One step placed in its flow: the place it is declared in, its own name, its members by name, and where it stands in
    /// the walk of the tree - so who holds whom is a comparison of two numbers, and its full dotted path is made only when
    /// something says it.
    /// </summary>
    public sealed class Placed
    {
        /// <summary>What a step that gathers nothing gathers: one empty set for every such place, and for a read that has none.</summary>
        internal static readonly IReadOnlySet<string> NothingGathered = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The members declared directly in this place, by name, the first declared where siblings share one.</summary>
        private Dictionary<string, Placed>? _members;

        /// <summary>The members declared directly in this place, in declaration order.</summary>
        private List<Placed>? _ordered;

        /// <summary>The inputs of the workflow this step uses, by name; null where it uses none.</summary>
        private readonly Lazy<ILookup<string, FlowInput>>? _inputs;

        internal Placed(WorkflowStep step, Placed? parent, string name, int index, bool isRecovery)
        {
            Step = step;
            Parent = parent;
            Name = name;
            Index = index;
            Turn = index;
            Last = index;
            IsRecovery = isRecovery;
            Same = this;
            Gathers = step.Gather.Count == 0 ? NothingGathered : new HashSet<string>(step.Gather, StringComparer.Ordinal);
            _inputs = step.Use is { } use ? new(() => Work.Each(use.Inputs).ToLookup(input => input.Name, StringComparer.Ordinal)) : null;
        }

        /// <summary>The step as it was read; for a recovery's place, the recovery as a group (<see cref="FlowRecover.Declaration"/>).</summary>
        public WorkflowStep Step { get; }

        /// <summary>
        /// The names of the lists the step gathers of its members' outputs (<see cref="WorkflowStep.Gather"/>), as a set made
        /// once as the tree is placed: what a gather asks each key of a member's output of, and a route a member it reads, never
        /// the list walked for each.
        /// </summary>
        public IReadOnlySet<string> Gathers { get; }

        /// <summary>
        /// The place it is declared in - its group, the recovery's place for one of the recovery's steps, the step that uses
        /// a workflow for that workflow's recovery - or <see langword="null"/> at the flow's top level and for the flow's own
        /// recovery. Each read is a step of the work of whatever asks it (<see cref="Work.Step"/>), so a walk out through
        /// the groups counts as the work it is, however it is written.
        /// </summary>
        public Placed? Parent
        {
            get
            {
                Work.Step();
                return field;
            }
        }

        /// <summary>Its own segment of a path: the step's name, or <see cref="Recovery"/> for a recovery's place.</summary>
        public string Name { get; }

        /// <summary>Its place in the walk of the tree, a group before its members (<see cref="Tree.All"/>): the number a run's records name it by.</summary>
        public int Index { get; }

        /// <summary>
        /// Where the step stands among the run's declared steps as they start (<see cref="FlowAdmissionOrder"/>): its place (<see cref="Index"/>), save
        /// that siblings that wait on the same steps, so may start together, take the places they hold among them the longest first
        /// (<see cref="WorkflowStep.Took"/>). Where no run says how long one of them takes, or two of them hold one tree against each other,
        /// so that the second works on what the first left, they stand as the workflow declares them.
        /// </summary>
        public int Turn { get; internal set; }

        /// <summary>The place in the walk of the last step its own subtree holds: its own where it holds none.</summary>
        public int Last { get; internal set; }

        /// <summary>Whether this is a recovery's own place - the flow's, or a used workflow's - rather than a step of it.</summary>
        public bool IsRecovery { get; }

        /// <summary>
        /// Whether an instance of this place is a visit of the recovery: its place is a recovery's own and something raised it.
        /// The one test of it that every reader of a run's records asks of a record
        /// (<see cref="FlowStepRecord.IsRecoveryVisit"/>) and the engine asks of the instance it made of one
        /// (<see cref="FlowInstance.IsRecoveryVisit"/>). What the
        /// record says of its own kind (<see cref="FlowStepRecord.Group"/>) never decides it, because the engine makes a visit
        /// of the recovery a block by its place whatever the record says.
        /// </summary>
        /// <param name="raised">Whether the instance names what raised it.</param>
        public bool IsRecoveryVisit(bool raised) => IsRecovery && raised;

        /// <summary>The recovery of the workflow this step uses, placed under it, where the workflow declares one.</summary>
        public Placed? Recovery { get; internal set; }

        /// <summary>
        /// The first place declared at this one's path - itself, save where it is a later duplicate of a sibling of its own
        /// name, or stands under such a later group, or is a step named as the recovery beside it (each refused by the
        /// validator): what the path names, as a reader by path finds it - a path through a recovery always reads the
        /// recovery.
        /// </summary>
        public Placed Same { get; internal set; }

        /// <summary>
        /// The place whose <c>onFailure</c> decides for this one (<see cref="Tree.OnFailureOf"/>): found once as the tree is
        /// placed, from its own and its group's, so no reader walks out to the top for it.
        /// </summary>
        internal Placed? Deciding { get; set; }

        /// <summary>
        /// The nearest of this place and the groups around it that says <c>always</c>, or <see langword="null"/> where none
        /// does (<see cref="Tree.AlwaysAround"/>): found once as the tree is placed, from its group's, so no reader walks out
        /// to the top for it.
        /// </summary>
        internal Placed? AlwaysFrom { get; set; }

        /// <summary>
        /// The recovery's place a failure handed to the recovery from inside this one reaches where a workflow used here or
        /// around it declares one, or <see langword="null"/> where none does (<see cref="Tree.RecoveryReaching"/>): found once
        /// as the tree is placed, from its group's, so no reader walks out to the top for it.
        /// </summary>
        internal Placed? Recovering { get; set; }

        /// <summary>
        /// The nearest of this place and the groups around it that uses a workflow, or <see langword="null"/> where none
        /// does: the use that fills the inputs a step declared in this place reads. Found once as the tree is placed, from
        /// its group's.
        /// </summary>
        internal Placed? User { get; set; }

        /// <summary>
        /// The number of the path this place names first (<see cref="Same"/>), in a walk of the paths each before the paths
        /// under it: read through <see cref="Same"/>, so every place at one path has one.
        /// </summary>
        internal int PathIn { get; set; }

        /// <summary>The number of the last path under the one this place names first: its own where none is.</summary>
        internal int PathLast { get; set; }

        /// <summary>
        /// Whether its path names a step, as a reader by path finds one (<see cref="Tree.At"/>): every place but one under a
        /// later group of an earlier one's name that the earlier holds none of (a duplicate the validator refuses), and the
        /// places under it. A name is looked for among the members of a path that names one alone.
        /// </summary>
        internal bool Named { get; set; }

        /// <summary>
        /// Whether a recovery's own place is at the path this one names first (<see cref="Same"/>): read through
        /// <see cref="Same"/>, so every place at one path says the same, a step named as the recovery beside it too.
        /// </summary>
        internal bool AtRecovery { get; set; }

        /// <summary>The members declared directly in it, in declaration order.</summary>
        public IReadOnlyList<Placed> Members => _ordered ?? (IReadOnlyList<Placed>)[];

        /// <summary>
        /// Its path among the flow - its name, a member's under its group's, a recovery's step under its place - made now,
        /// by walking the places it sits in: linear in its depth, and made only where something says it.
        /// </summary>
        public string Path
        {
            get
            {
                var length = Name.Length;

                for (var at = Parent; at is not null; at = at.Parent)
                {
                    length += at.Name.Length + 1;
                }

                return Work.Text(string.Create(length, this, static (span, place) =>
                {
                    var end = span.Length;

                    for (var at = place; at is not null; at = at.Parent)
                    {
                        if (end < span.Length)
                        {
                            span[--end] = '.';
                        }

                        end -= at.Name.Length;
                        at.Name.AsSpan().CopyTo(span[end..]);
                    }
                }));
            }
        }

        /// <summary>
        /// Whether <paramref name="other"/>'s path is under this place's own (<see cref="Same"/>): it is declared inside this
        /// place's own subtree, itself not among them - or, in a definition refused for two steps of one path, inside one of
        /// its path's. One look, a step of the work of whatever asks it (<see cref="Work.Step"/>), so a reader that asks it
        /// of every step for each of some is seen to.
        /// </summary>
        /// <param name="other">Another place of the same tree.</param>
        public bool Owns(Placed other)
        {
            ArgumentNullException.ThrowIfNull(other);

            Work.Step();
            return other.Same.PathIn > Same.PathIn && other.Same.PathIn <= Same.PathLast;
        }

        /// <summary>
        /// Whether a reader whose world ends at the use <paramref name="boundary"/> - none past every use - reads
        /// <paramref name="group"/>: what it binds for what is in it - its work item and the item's index, its iteration - and,
        /// of a step, what it yields: a place declared inside the use, never the use itself, whose own keys are the calling
        /// workflow's, nor a place around it (V61). The one rule of how far a used workflow's world reaches, which the check
        /// (<see cref="WorkflowValidator"/>, every test of that edge through its one asker) and the run
        /// (<see cref="FlowCoordinator"/>, its read of a loop's binding) each ask of the use they find around a reader, so the
        /// two never read past it apart.
        /// </summary>
        /// <param name="boundary">The use the reader's world ends at, or <see langword="null"/> past every use.</param>
        /// <param name="group">The place read: a group whose binding is read, a step whose output is.</param>
        public static bool InTheWorldOf(Placed? boundary, Placed group)
        {
            ArgumentNullException.ThrowIfNull(group);

            return boundary is null || boundary.Owns(group);
        }

        /// <summary>Whether this place's path is <paramref name="scope"/>'s or holds it: a reader there is inside it.</summary>
        /// <param name="scope">A scope of the same tree, or <see langword="null"/> for the flow's top level.</param>
        public bool Holds(Placed? scope) => scope is not null && (ReferenceEquals(scope.Same, Same) || Owns(scope));

        /// <summary>The member of this place named <paramref name="name"/>, the first declared, where one is.</summary>
        /// <param name="name">The bare name.</param>
        public Placed? Member(string name) => _members?.GetValueOrDefault(name);

        /// <summary>The input named <paramref name="name"/> of the workflow this step uses, the first declared, where it uses one that declares one.</summary>
        /// <param name="name">The input's name.</param>
        public FlowInput? Input(string name) => _inputs?.Value[name].FirstOrDefault();

        /// <summary>
        /// The place one segment of a path names under this one: the recovery of the workflow it uses at
        /// <see cref="Recovery"/>, and else the member of that name.
        /// </summary>
        /// <param name="segment">One segment of a path.</param>
        public Placed? Child(string segment)
            => segment == FlowScope.Recovery && Recovery is { } recovery ? recovery : Member(segment);

        /// <summary>Its path and its step, as a reader of both takes them.</summary>
        /// <param name="path">Its path, made now (<see cref="Path"/>).</param>
        /// <param name="step">The step as it was read.</param>
        public void Deconstruct(out string path, out WorkflowStep step)
        {
            path = Path;
            step = Step;
        }

        /// <summary>Places <paramref name="member"/> among this place's own members.</summary>
        internal void Add(Placed member)
        {
            (_ordered ??= []).Add(member);
            (_members ??= new(StringComparer.Ordinal)).TryAdd(member.Name, member);
        }
    }

    /// <summary>
    /// A definition's steps placed as one tree: the flow's top level, the flow's recovery, and every place in walk order -
    /// and the lookups every reader of a name asks, each walking places, never a dotted path.
    /// </summary>
    public sealed class Tree
    {
        /// <summary>The flow's top-level steps, by name, the first declared where two share one.</summary>
        private readonly Dictionary<string, Placed> _top = new(StringComparer.Ordinal);

        /// <summary>
        /// Places every step of <paramref name="definition"/> once, a group before its members, each used workflow's
        /// recovery after the members of the step that uses it, and the flow's recovery after every step of the flow: on a
        /// stack of the lists still to walk, so however deep the groups nest, nothing is recursed through and each step is
        /// placed in one step of work.
        /// </summary>
        internal Tree(WorkflowDefinition definition)
        {
            var all = new List<Placed>();
            var top = new List<Placed>();
            var lists = new Stack<(IReadOnlyList<WorkflowStep> Steps, Placed? Parent, int Next, bool Recovery)>();

            // What is walked next is pushed last: the flow's recovery is walked after every step of the flow.
            if (definition.Recover is { } recover)
            {
                lists.Push(([recover.Declaration], null, 0, true));
            }

            lists.Push((definition.Steps, null, 0, false));

            while (lists.TryPop(out var at))
            {
                if (at.Next >= at.Steps.Count)
                {
                    continue;
                }

                Work.Step();

                var step = at.Steps[at.Next];
                var placed = new Placed(step, at.Parent, at.Recovery ? FlowScope.Recovery : step.Name, all.Count, at.Recovery);

                all.Add(placed);

                if (at.Recovery && at.Parent is { } user)
                {
                    user.Recovery = placed;
                }
                else if (at.Parent is { } group)
                {
                    group.Add(placed);
                }
                else if (at.Recovery)
                {
                    Recovery = placed;
                }
                else
                {
                    top.Add(placed);
                    _top.TryAdd(placed.Name, placed);
                }

                // Its next sibling, then the recovery of a workflow it uses - which hangs from the step under the same
                // reserved name the flow's own does at the root - then its members, walked first.
                lists.Push(at with { Next = at.Next + 1 });

                if (!at.Recovery && step.Use?.Recover is { } called)
                {
                    lists.Push(([called.Declaration], placed, 0, true));
                }

                lists.Push((step.Steps, placed, 0, false));
            }

            // Each place's subtree ends where its last member's does: the walk gave every member a later place than its
            // group, so read back from the end, each subtree is whole before the group it ends.
            for (var index = all.Count - 1; index >= 0; index--)
            {
                if (all[index].Parent is { } parent && all[index].Last > parent.Last)
                {
                    parent.Last = all[index].Last;
                }
            }

            All = Work.Looked(all);
            Top = top;
            _answers = definition.Answers;
            _names = new(() => new Names(this, static _ => true));
            _reasonNames = new(() => new Names(this, static member => member.Step.Type == "reason"));
            _byType = new(() => Declared.Where(placed => placed.Step.Type is not null).ToLookup(placed => placed.Step.Type!, StringComparer.Ordinal));
            _using = new(() => [.. Declared.Where(placed => placed.Step.Use is not null)]);
            _byName = new(() => Work.Each(_byPath).Where(placed => !placed.IsRecovery).GroupBy(placed => placed.Name, StringComparer.Ordinal).ToDictionary(named => named.Key, named => named.ToList(), StringComparer.Ordinal));
            Paths();
            Turns(all);
        }

        /// <summary>
        /// Gives the steps of <paramref name="all"/> their turns (<see cref="Placed.Turn"/>): each set of siblings of one group that wait on the same steps,
        /// none a group, nor raised by another's ending. One order of all the steps, whichever two are compared: a rule told of two at a time, which
        /// falls back to the workflow's order where one of them has no length, would go round in a ring. A set two of which cannot run at once
        /// (<see cref="OneAfterAnother"/>) keeps the order declared, which says what each works on, and not only when.
        /// </summary>
        private void Turns(List<Placed> all)
        {
            // A run no earlier one tells of, as most definitions read are, costs no more than the look.
            if (!all.Any(placed => placed.Step.Took is not null))
            {
                return;
            }

            foreach (var together in Work.Each(all).Where(placed => placed.Step is { Type: not null, On: null }).GroupBy(placed => (placed.Parent?.Index, string.Join('\n', placed.Step.DependsOn.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)))))
            {
                var siblings = together.ToList();

                if (siblings.Count > 1 && siblings.All(placed => placed.Step.Took is not null) && !OneAfterAnother(siblings))
                {
                    foreach (var (longest, at) in siblings.OrderByDescending(placed => placed.Step.Took).Zip(siblings.Select(placed => placed.Index).ToList()))
                    {
                        longest.Turn = at;
                    }
                }
            }
        }

        /// <summary>
        /// Whether two of <paramref name="siblings"/> run one after the other whatever the run's limits: they hold one tree, or the remote, against each other
        /// (<see cref="FlowClaims.Of"/>), or one runs with nothing beside it. What only a run knows is taken for what keeps them apart: a <c>run</c> step's runner writes its
        /// tree, and two steps that work on targets, or go on with one step's work, share a tree. What each tree is held at is kept as they are met, so each step is looked at once.
        /// </summary>
        private bool OneAfterAnother(IReadOnlyList<Placed> siblings)
        {
            var held = new Dictionary<string, FlowTreeLevel>(StringComparer.Ordinal);

            foreach (var placed in Work.Each(siblings))
            {
                var step = placed.Step;
                var agent = step.WorksOnTargets ? nameof(step.WorksOnTargets)
                    : step.Type == "reason" && ResumeChain.RootOf(this, placed) is var root && !ReferenceEquals(root, step) ? root.In ?? root.Name
                    : null;

                if (step.Alone == true || FlowClaims.Of(step, EveryRunnerWrites.Facts, agent).Any(Held))
                {
                    return true;
                }
            }

            return false;

            bool Held(FlowClaim claim)
            {
                var level = held.GetValueOrDefault(claim.Tree);

                if (FlowClaims.Meets(claim.Kind, level))
                {
                    return true;
                }

                held[claim.Tree] = (FlowTreeLevel)Math.Max((int)level, (int)FlowClaims.LevelOf(claim.Kind));
                return false;
            }
        }

        /// <summary>What a definition read with no configuration takes of its runners: that each writes the tree it works in.</summary>
        private sealed class EveryRunnerWrites : IFlowRunnerFacts
        {
            public static EveryRunnerWrites Facts { get; } = new();

            public bool WritesTree(string runner) => true;
        }

        /// <summary>The answers the workflow gives beforehand, by the kind of question.</summary>
        private readonly IReadOnlyDictionary<string, FlowAnswer> _answers;

        /// <summary>The answer given beforehand to each kind asked of, for what each place holds, by the place's number (<see cref="AnswerTo"/>).</summary>
        private readonly ConcurrentDictionary<string, FlowConfiguredAnswer?[]> _answersWithin = new(StringComparer.Ordinal);

        /// <summary>The first place declared at each path, by the path it is under and its own segment (<see cref="FirstUnder"/>).</summary>
        private readonly Dictionary<(Placed? Under, string Segment), Placed> _firsts = [];

        /// <summary>How many paths the tree's places name: each place's <see cref="Placed.Same"/> is one.</summary>
        internal int PathCount { get; private set; }

        /// <summary>Every place, by the path it is at in the order of the paths (<see cref="Placed.PathIn"/>), each path's in walk order.</summary>
        private Placed[] _byPath = [];

        /// <summary>Where each path's places begin in <see cref="_byPath"/>, by <see cref="Placed.PathIn"/>, and one past the last at the end.</summary>
        private int[] _pathStart = [];

        /// <summary>
        /// What each path names, as a reader by path finds it - the first place declared at it, save that a recovery takes
        /// its path from a step of its name beside it, as a path through a recovery always reads the recovery (a step named
        /// so is refused for its reserved name) - and from that each place's <see cref="Placed.Same"/>, the policy that
        /// decides for it (<see cref="Placed.Deciding"/>), the always group it is in (<see cref="Placed.AlwaysFrom"/>), the
        /// recovery a failure in it reaches (<see cref="Placed.Recovering"/>), the use around it (<see cref="Placed.User"/>), and
        /// where its path stands among the paths, so whether a path is under another is a comparison of two numbers
        /// (<see cref="Placed.Owns"/>). Three walks of the places, each place one step of each: linear in the steps, however
        /// deep they nest.
        /// </summary>
        private void Paths()
        {
            // A walk with each recovery before the steps beside it, a group before its members: a path's first place is
            // its recovery where one is at it, else the first declared, and a place under a later duplicate of a group is
            // the earlier group's member of its name, where that group has one.
            var lists = new Stack<(IReadOnlyList<Placed> Places, int Next)>();

            lists.Push((Recovery is { } recovery ? [recovery, .. Top] : Top, 0));

            while (lists.TryPop(out var at))
            {
                if (at.Next >= at.Places.Count)
                {
                    continue;
                }

                Work.Step();

                var placed = at.Places[at.Next];

                placed.Same = _firsts.TryAdd((placed.Parent?.Same, placed.Name), placed) ? placed : _firsts[(placed.Parent?.Same, placed.Name)];
                placed.Same.AtRecovery |= placed.IsRecovery;

                lists.Push(at with { Next = at.Next + 1 });
                lists.Push((placed.Recovery is { } called ? [called, .. placed.Members] : placed.Members, 0));
            }

            // The paths form a tree of their own - each path's first place under the path its group is at - numbered in one
            // walk of it, each path before the paths under it, and each path's own the last number under it.
            foreach (var placed in All)
            {
                Work.Step();

                // A path names a step where its group's path does and the first place there holds one of its name: under a
                // later group of an earlier one's name, a step the earlier holds none of is at a path that names nothing.
                placed.Named = placed.Parent is not { } parent || (parent.Named && parent.Same.Child(placed.Name) is not null);

                // The policy that decides for a place is the one the step at its path writes, else its group's: placed
                // before it, so found already - one look for each place, however deep.
                placed.Deciding = placed.Named && placed.Same.Step.OnFailure is not null ? placed.Same : placed.Parent?.Deciding;
                placed.AlwaysFrom = placed.Step.Always is true ? placed : placed.Parent?.AlwaysFrom;
                placed.Recovering = placed.Recovery?.Same ?? placed.Parent?.Recovering;
                placed.User = placed.Step.Use is not null ? placed : placed.Parent?.User;

                if (!ReferenceEquals(placed.Same, placed))
                {
                    continue;
                }

                if (placed.Parent is { } group)
                {
                    (_under.TryGetValue(group.Same, out var held) ? held : _under[group.Same] = []).Add(placed);
                }
                else
                {
                    _outermost.Add(placed);
                }
            }

            var number = 0;
            var paths = new Stack<(Placed? Path, List<Placed>? Below, int Next)>();

            paths.Push((null, _outermost, 0));

            while (paths.TryPop(out var at))
            {
                if (at.Below is null || at.Next >= at.Below.Count)
                {
                    if (at.Path is { } done)
                    {
                        done.PathLast = number - 1;
                    }

                    continue;
                }

                Work.Step();

                var path = at.Below[at.Next];

                path.PathIn = number++;
                paths.Push(at with { Next = at.Next + 1 });
                paths.Push((path, _under.GetValueOrDefault(path), 0));
            }

            PathCount = number;

            // Every place by its path's number, each path's in walk order: the places under a path are one stretch of it.
            _pathStart = new int[number + 1];

            foreach (var placed in All)
            {
                _pathStart[placed.Same.PathIn + 1]++;
            }

            for (var at = 1; at <= number; at++)
            {
                _pathStart[at] += _pathStart[at - 1];
            }

            _byPath = new Placed[All.Count];

            var filled = (int[])_pathStart.Clone();

            foreach (var placed in All)
            {
                _byPath[filled[placed.Same.PathIn]++] = placed;
            }
        }

        /// <summary>
        /// Every place, in walk order: a group before its members, each recovery's place before its steps - the steps of the
        /// flow in the order declared, a used workflow's recovery after the members of the step that uses it, and the flow's
        /// own recovery last. A place's number in it (<see cref="Placed.Index"/>) is how a run's records name a declared step
        /// (<see cref="FlowStepRecord.Place"/>, <see cref="FlowEvent.Place"/>, <see cref="FlowRecoveryThread.Place"/>): the
        /// definition a run froze as it began gives the same numbers to every session of it, so this order is a contract of a
        /// run's files, and it changes only with a new schema of them. Each read of one is a step of the work of whatever asks it
        /// (<see cref="Work.Looked"/>).
        /// </summary>
        public IReadOnlyList<Placed> All { get; }

        /// <summary>The flow's top-level steps, in declaration order.</summary>
        public IReadOnlyList<Placed> Top { get; }

        /// <summary>The flow's own recovery's place, where the workflow declares one.</summary>
        public Placed? Recovery { get; }

        /// <summary>Every declared step, in walk order: every place but a recovery's own.</summary>
        public IEnumerable<Placed> Declared => All.Where(placed => !placed.IsRecovery);

        /// <summary>
        /// The declared steps of <paramref name="type"/>, in walk order: found for every type in one walk, the first time one
        /// asks, so what a run's step reads of the definition as it starts - the pull request's base, the remote a push names,
        /// the tests that run in shards - is a look at the few it is about, never a walk of the definition for each step.
        /// </summary>
        /// <param name="type">A step's type.</param>
        public IEnumerable<Placed> OfType(string type) => Work.Each(_byType.Value[type]);

        /// <summary>The declared steps that use a workflow, in walk order: found in one walk, as those of a type are (<see cref="OfType"/>).</summary>
        public IEnumerable<Placed> Using => Work.Each(_using.Value);

        /// <summary>The members of <paramref name="scope"/>, in declaration order: the flow's top level where it is none.</summary>
        /// <param name="scope">A place of this tree, or <see langword="null"/> for the top level.</param>
        public IReadOnlyList<Placed> MembersOf(Placed? scope) => scope is null ? Top : scope.Members;

        /// <summary>The member of <paramref name="scope"/> named <paramref name="name"/>, the first declared, where one is.</summary>
        /// <param name="name">The bare name.</param>
        /// <param name="scope">A place of this tree, or <see langword="null"/> for the top level.</param>
        public Placed? Member(string name, Placed? scope)
        {
            ArgumentNullException.ThrowIfNull(name);
            return scope is null ? _top.GetValueOrDefault(name) : scope.Named ? scope.Same.Member(name) : null;
        }

        /// <summary>
        /// A name a sibling only: the way <c>dependsOn</c> and <c>on.step</c> are read. A dependency is an earlier
        /// sibling, a handler and its source are instances of one scope, and neither is looked for anywhere else.
        /// </summary>
        /// <param name="name">The name, as written.</param>
        /// <param name="scope">The place that declares the step naming it, or <see langword="null"/> for the top level.</param>
        public Placed? SiblingOf(string name, Placed? scope) => Member(name, scope);

        /// <summary>
        /// A bare name looked up as most names are: among the members of <paramref name="scope"/>, then the members of each
        /// place around it, outward to the flow's top level; the nearest scope's holds. A member of a group the reader is not
        /// in is never found this way: from outside, it is read by its path (<see cref="Read"/>). What every name finds from
        /// every path is found in one walk (<see cref="Names"/>), so however many names are read, however deep, each is one look.
        /// </summary>
        /// <param name="name">The bare name, as written.</param>
        /// <param name="scope">The scope the name is read in (see the class's remarks).</param>
        public Placed? Resolve(string name, Placed? scope)
        {
            ArgumentNullException.ThrowIfNull(name);
            return _names.Value.From(name, scope).Found;
        }

        /// <summary>
        /// The place declared beside what <paramref name="name"/> finds from <paramref name="scope"/> (<see cref="Resolve"/>)
        /// that holds <paramref name="scope"/> - the group around a reader there that a redirect to it leaves - looked for
        /// among the paths under the one that holds the name, so however deep the reader stands it is one look;
        /// <see langword="null"/> where the members of <paramref name="scope"/> itself hold what it finds, so the reader stands
        /// beside it, or nothing is found.
        /// </summary>
        /// <param name="name">The bare name, as written.</param>
        /// <param name="scope">The scope the name is read in (see the class's remarks).</param>
        public Placed? Holder(string name, Placed? scope)
        {
            ArgumentNullException.ThrowIfNull(name);

            var (holding, found) = _names.Value.From(name, scope);

            if (found is null || scope is null || ReferenceEquals(holding, scope.Same))
            {
                return null;
            }

            var beside = holding is null ? _outermost : _under[holding];

            return beside[Last(beside, scope.Same.PathIn, path => path.PathIn)];
        }

        /// <summary>
        /// The reason step <paramref name="name"/> names from <paramref name="scope"/>, as the engine finds the step a
        /// resume names: a member of the scope, else of each scope around it, outward to the flow's top level - a member of
        /// another type passed over; null where none is. Found as <see cref="Resolve"/> finds one.
        /// </summary>
        /// <param name="name">The name a resume writes.</param>
        /// <param name="scope">The scope the resuming step is declared in, or <see langword="null"/> for the top level.</param>
        public Placed? ReasonStepNamed(string name, Placed? scope)
        {
            ArgumentNullException.ThrowIfNull(name);
            return _reasonNames.Value.From(name, scope).Found;
        }

        /// <summary>What each name finds from each path, made the first time a name is looked up (<see cref="Names"/>).</summary>
        private readonly Lazy<Names> _names;

        /// <summary>What each name finds from each path where a reason step alone answers (<see cref="ReasonStepNamed"/>).</summary>
        private readonly Lazy<Names> _reasonNames;

        /// <summary>Every step of each name, in the order of their paths (<see cref="Inside"/>), made the first time one asks.</summary>
        private readonly Lazy<Dictionary<string, List<Placed>>> _byName;

        /// <summary>Every declared step of each type, in walk order (<see cref="OfType"/>).</summary>
        private readonly Lazy<ILookup<string, Placed>> _byType;

        /// <summary>Every declared step that uses a workflow, in walk order (<see cref="Using"/>).</summary>
        private readonly Lazy<IReadOnlyList<Placed>> _using;

        /// <summary>The paths declared directly under each path, in the order of the paths (<see cref="Placed.PathIn"/>).</summary>
        private readonly Dictionary<Placed, List<Placed>> _under = new(ReferenceEqualityComparer.Instance);

        /// <summary>The paths of the top level, in the order of the paths.</summary>
        private readonly List<Placed> _outermost = [];

        /// <summary>The place in <paramref name="sorted"/> of the last one at or before <paramref name="at"/>, halving it; -1 where every one is after.</summary>
        private static int Last<T>(IReadOnlyList<T> sorted, int at, Func<T, int> from)
        {
            var (low, high) = (0, sorted.Count);

            while (low < high)
            {
                var middle = low + ((high - low) / 2);

                (low, high) = from(sorted[middle]) <= at ? (middle + 1, high) : (low, middle);
            }

            return low - 1;
        }

        /// <summary>
        /// What each name finds from each path of a tree: the member of that name of the nearest path, from it out to the top
        /// level, that holds one. Found for every name in one walk of the paths in their order, each name's answer kept where
        /// it changes - at a path that holds the name, and past the last path under it - so two are kept for each name a path
        /// holds, however many names are read and however deep, and a look halves the answers of one name. A path's answer is
        /// its own, whatever place of it asks: what it holds is its first place's members (<see cref="Member(string, Placed?)"/>).
        /// </summary>
        private sealed class Names
        {
            /// <summary>Each name's answers: what it finds, and the path that holds it - none for the top level - from the path numbered so on.</summary>
            private readonly Dictionary<string, List<(int From, Placed? Holding, Placed? Found)>> _answers = new(StringComparer.Ordinal);

            /// <param name="tree">The tree.</param>
            /// <param name="answers">Whether a member is one a name may find; one that is not is passed over.</param>
            public Names(Tree tree, Func<Placed, bool> answers)
            {
                var around = new Stack<(Placed? Path, List<Placed> Held)>();
                var found = new Dictionary<string, Stack<(Placed? Holding, Placed Found)>>(StringComparer.Ordinal);

                Enter(null, TopLevel);

                for (var at = 0; at < tree.PathCount; at++)
                {
                    var path = tree._byPath[tree._pathStart[at]].Same;

                    while (around.Peek() is { Path: { } inside } && inside.PathLast < at)
                    {
                        Leave(at);
                    }

                    Enter(path, at);
                }

                void Enter(Placed? path, int at)
                {
                    Work.Step();

                    // The first declared of a name is the one it finds: a later sibling of its name holds nothing of it.
                    var held = Work.Each(tree.MembersOf(path)).Where(member => ReferenceEquals(tree.Member(member.Name, path), member) && answers(member)).ToList();

                    foreach (var member in held)
                    {
                        (found.TryGetValue(member.Name, out var kept) ? kept : found[member.Name] = new()).Push((path, member));
                        Answer(member.Name, at);
                    }

                    around.Push((path, held));
                }

                void Leave(int at)
                {
                    foreach (var member in Work.Each(around.Pop().Held))
                    {
                        found[member.Name].Pop();
                        Answer(member.Name, at);
                    }
                }

                void Answer(string name, int at)
                {
                    var (holding, member) = found[name].TryPeek(out var nearest) ? nearest : (null, (Placed?)null);
                    var told = _answers.TryGetValue(name, out var kept) ? kept : _answers[name] = [];

                    // Where one path ends and the next begins, the later says what is found from there.
                    if (told is [.., var last] && last.From == at)
                    {
                        told.RemoveAt(told.Count - 1);
                    }

                    told.Add((at, holding, member));
                }
            }

            /// <summary>The number the top level is asked by: before every path's.</summary>
            private const int TopLevel = -1;

            /// <summary>What <paramref name="name"/> finds from <paramref name="scope"/>, and the path that holds it, none for the top level: one look.</summary>
            /// <param name="name">The bare name.</param>
            /// <param name="scope">A place of the tree, or <see langword="null"/> for the top level.</param>
            public (Placed? Holding, Placed? Found) From(string name, Placed? scope)
            {
                Work.Step();

                return _answers.TryGetValue(name, out var told) && Last(told, scope?.Same.PathIn ?? TopLevel, answer => answer.From) is >= 0 and var at
                    ? (told[at].Holding, told[at].Found)
                    : default;
            }
        }

        /// <summary>
        /// The step a read names, with the names after it - the members of its output, or the engine's facts of it - or
        /// <see langword="null"/> where it names none. The first name is looked up as <see cref="Resolve"/> looks a bare
        /// name up; each name after it that names a member of the step found so far goes down into it: a block's member is
        /// the member, and a <c>repeat</c>'s the member's last iteration. A <c>forEach</c>'s member read from outside it
        /// is nothing - it would be one of many, and nothing says which - and <paramref name="why"/> says so; from inside
        /// it, the member is the reader's own item's.
        /// </summary>
        /// <param name="names">The names the read leads with, in order, up to its first index (<see cref="WorkflowExpressions.Read.Names"/>, <see cref="FlowExpression.Path.Names"/>).</param>
        /// <param name="scope">The scope the read is made in (see the class's remarks).</param>
        /// <param name="why">Why nothing was named where a <c>forEach</c> holds the member; <see langword="null"/> otherwise.</param>
        public (Placed Step, IReadOnlyList<string> After)? Read(IReadOnlyList<string> names, Placed? scope, out string? why)
        {
            ArgumentNullException.ThrowIfNull(names);

            why = null;

            if (names.Count == 0 || Resolve(names[0], scope) is not { } step)
            {
                return null;
            }

            var next = 1;

            while (next < names.Count && step.Same.Member(names[next]) is { } member)
            {
                if (step.Step.ForEach is not null && !step.Same.Holds(scope?.Same))
                {
                    why = $"'{step.Path}' runs a forEach: read from outside it, a member is one of many, and nothing says which";
                    return null;
                }

                step = member;
                next++;
            }

            // A use run once for each item leaves its outputs on each item's own.
            if (next < names.Count && step.Step is { ForEach: not null, Use: { } use } && !step.Same.Holds(scope?.Same) && use.Outputs.Any(output => output.Name == names[next]))
            {
                why = $"'{step.Path}' runs a forEach: read from outside it, its output '{names[next]}' is one of many, and nothing says which - have the group around it gather '{names[next]}', which joins the lists of every item, and read that";
                return null;
            }

            return (step, [.. names.Skip(next)]);
        }

        /// <summary>
        /// Every step named <paramref name="name"/> declared anywhere inside <paramref name="group"/> - one of its members,
        /// or one nested deeper in a group among them - in declaration order. A bare name read inside the group reaches a
        /// member of a scope around the reader and no deeper; this is how a refusal says where the step it did not reach
        /// is, and so by what path it is read.
        /// </summary>
        /// <param name="name">The bare name, as written.</param>
        /// <param name="group">The group looked in.</param>
        public IEnumerable<Placed> Inside(string name, Placed group)
        {
            ArgumentNullException.ThrowIfNull(group);

            // The steps of the name under the group's path are one stretch of those of the name by path - its own subtree's,
            // and in a definition refused for two groups of one path, the other's too - told in the order they are declared.
            var found = new List<Placed>();

            if (_byName.Value.TryGetValue(name, out var named))
            {
                for (var at = Last(named, group.Same.PathIn, step => step.Same.PathIn) + 1; at < named.Count && named[at].Same.PathIn <= group.Same.PathLast; at++)
                {
                    Work.Step();
                    found.Add(named[at]);
                }
            }

            found.Sort(static (one, other) => one.Index.CompareTo(other.Index));
            return found;
        }

        /// <summary>
        /// The place <paramref name="path"/> names, its segments walked from the top - at <see cref="FlowScope.Recovery"/>
        /// first, the flow's recovery, and under a step that uses a workflow, that workflow's - or <see langword="null"/>
        /// where a segment names nothing.
        /// </summary>
        /// <param name="path">A step's path among the flow.</param>
        public Placed? At(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return Walk(path, whole: true, named: true);
        }

        /// <summary>
        /// The declared step a record of a run names: the one owner of how it names one. A record that holds a place names the
        /// step of that number in the walk (<see cref="All"/>), whose own name is the one beside it; one that holds none, as a
        /// release up to 0.7.2 wrote every one, names it by its dotted path - where a visit of a recovery stands in the scope
        /// its failure happened in, which is no place of the recovery itself, so a path that ends at the reserved name and
        /// names nothing is the recovery a failure in that scope reaches (<see cref="RecoveryReaching"/>); and where the
        /// instance one item or one iteration of a loop is was recorded one name under its loop, the loop's own again
        /// (<c>rounds.items.items</c>), which is the loop. Told of each record and never of a run, for a run an older release
        /// began goes on with records of both. <see langword="null"/> where it names none, with why.
        /// </summary>
        /// <param name="step">What the record calls the step: its own name beside a place, else its dotted path.</param>
        /// <param name="place">The number the record holds; <see langword="null"/> where it holds none.</param>
        /// <param name="why">Why it names no step of this definition, after the words that say whose record it is; <see langword="null"/> where it names one.</param>
        public Placed? PlaceOf(string step, int? place, out string? why)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(step);

            if (place is not { } number)
            {
                var placed = At(step) ?? (ScopeOf(step) is { } around && !string.IsNullOrWhiteSpace(around) ? BesideNothing(step, around) : null);

                why = placed is null ? $"names step '{step}', and the run's definition holds none there" : null;
                return placed;
            }

            var held = PlaceAt(number, out why);

            if (held is not null && !string.Equals(held.Name, step, StringComparison.Ordinal))
            {
                why = $"names step {number.ToString(CultureInfo.InvariantCulture)} of the run's definition, which is '{held.Name}' and not '{step}'";
                return null;
            }

            return held;
        }

        /// <summary>
        /// What the dotted path <paramref name="path"/>, which names no declared step, is of in a record a release up to 0.7.2
        /// wrote (<see cref="PlaceOf(string, int?, out string?)"/>): the recovery a failure at <paramref name="around"/> reaches,
        /// or the loop at <paramref name="around"/> of which it is one item or one iteration; <see langword="null"/> for neither.
        /// No member of a loop answers to the loop's own name, for the validator refuses one (<see cref="Shadowings"/>).
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="around">The path less its last name.</param>
        private Placed? BesideNothing(string path, string around)
            => FlowScope.IsRecovery(path) ? RecoveryReaching(Nearest(around))
                : At(around) is { } loop && path.AsSpan(around.Length + 1).SequenceEqual(loop.Name) && loop.Step is { ForEach: not null } or { Repeat: not null } ? loop
                : null;

        /// <summary>The declared step <paramref name="record"/> is an instance of, as it names one (<see cref="PlaceOf(string, int?, out string?)"/>); null where it names none.</summary>
        /// <param name="record">A step's record.</param>
        public Placed? PlaceOf(FlowStepRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);

            return PlaceOf(record.Step, record.Place, out _);
        }

        /// <summary>Whether <paramref name="placed"/> is a place of this tree, and not one of another reading of the same definition: one look.</summary>
        /// <param name="placed">A place.</param>
        public bool Holds(Placed placed)
        {
            ArgumentNullException.ThrowIfNull(placed);

            return placed.Index < All.Count && ReferenceEquals(All[placed.Index], placed);
        }

        /// <summary>The declared step of one number in the walk (<see cref="All"/>); <see langword="null"/> where the definition holds none of it, with why.</summary>
        /// <param name="place">The number, as a record holds it.</param>
        /// <param name="why">Why there is none, after the words that say whose record it is; <see langword="null"/> where there is one.</param>
        public Placed? PlaceAt(int place, out string? why)
        {
            var held = place >= 0 && place < All.Count ? All[place] : null;

            why = held is null
                ? $"names step {place.ToString(CultureInfo.InvariantCulture)} of the run's definition, and the definition holds {All.Count.ToString(CultureInfo.InvariantCulture)}"
                : null;
            return held;
        }

        /// <summary>
        /// The first place declared at <paramref name="path"/>, whichever group at its group's path declares it: what
        /// <see cref="At"/> finds and, in a definition refused for two steps of one path, the step a later group of the path
        /// alone holds, which no name finds - so a check that asks whether a step is declared at a path is answered by every
        /// declaration of it. <see langword="null"/> where none is - or, where <paramref name="whole"/> is
        /// <see langword="false"/>, the first place at the longest part of the path one is declared at.
        /// </summary>
        /// <param name="path">A step's path among the flow.</param>
        /// <param name="whole">Whether the place is asked of the whole path, or of as much of it as is declared.</param>
        public Placed? FirstAt(string path, bool whole = true)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            return Walk(path, whole, named: false);
        }

        /// <summary>The first place declared at one segment under the path <paramref name="group"/> is at, as <see cref="FirstAt"/> finds it: one look.</summary>
        /// <param name="group">A place at the path it is under, or <see langword="null"/> for the top level.</param>
        /// <param name="segment">One segment of a path.</param>
        public Placed? FirstUnder(Placed? group, string segment)
        {
            ArgumentNullException.ThrowIfNull(segment);
            return _firsts.GetValueOrDefault((group?.Same, segment));
        }

        /// <summary>
        /// The deepest place <paramref name="scope"/> names, walked from the top as far as its segments name places: a
        /// scope whose last segments name nothing holds nothing, so a name read there is looked for from the place before
        /// them, as it would be through each scope around it. <see langword="null"/> for the top level.
        /// </summary>
        /// <param name="scope">A scope's path, or <see langword="null"/> for the top level.</param>
        public Placed? Nearest(string? scope) => scope is null ? null : Walk(scope, whole: false, named: true);

        /// <summary>
        /// The place whose <c>onFailure</c> decides for <paramref name="placed"/>: the step itself where it writes one, else
        /// the nearest place around it that does - the recovery's own for a step of it; null where none does. The one
        /// reading of which policy a failure goes by that the definition's check and the facts of a run both ask: found for
        /// every place once, as the tree is placed (<see cref="Placed.Deciding"/>), so asking it is one look at any depth.
        /// </summary>
        /// <param name="placed">A placed step.</param>
        public static Placed? OnFailureOf(Placed placed)
        {
            ArgumentNullException.ThrowIfNull(placed);

            Work.Step();
            return placed.Deciding;
        }

        /// <summary>
        /// The nearest of <paramref name="scope"/> and the groups around it that says <c>always</c>: the group whose steps,
        /// what is declared in <paramref name="scope"/> among them, run in the always phase; null where none does. The one
        /// reading of it that the definition's check and the facts of a run both ask: found for every place once, as the
        /// tree is placed (<see cref="Placed.AlwaysFrom"/>), so asking it is one look at any depth.
        /// </summary>
        /// <param name="scope">The group a step is declared in, or <see langword="null"/> for the flow's top level.</param>
        public static Placed? AlwaysAround(Placed? scope)
        {
            Work.Step();
            return scope?.AlwaysFrom;
        }

        /// <summary>
        /// The place of the recovery a failure handed to the recovery from inside <paramref name="scope"/> reaches, as the run
        /// finds it: the recovery of the nearest workflow used around it that declares one - by <paramref name="scope"/> itself,
        /// or a step around it - and else the flow's own; null where none does. A step's own failure is handed from the group
        /// it is declared in, never from itself. The one reading of it that the definition's check and the facts of a run both
        /// ask: found for every place once, as the tree is placed (<see cref="Placed.Recovering"/>), so asking it is one look
        /// at any depth.
        /// </summary>
        /// <param name="scope">The group a step is declared in, or <see langword="null"/> for the flow's top level.</param>
        public Placed? RecoveryReaching(Placed? scope)
        {
            Work.Step();
            return scope?.Recovering ?? Recovery;
        }

        /// <summary>
        /// The answer the workflow gives beforehand to a question of <paramref name="kind"/> about <paramref name="placed"/>: the
        /// nearest <c>answers</c> that names the kind - the step's own, then each group's around it from the inside out, where
        /// a use that governs itself is met the answers of the workflow it runs, after the groups within it and before the
        /// use step's own and the caller's groups - and the workflow's own last; null where none does. The places are walked
        /// as the workflow declares them: a step of a recovery is answered by what declares the recovery, never by the groups
        /// its source failed in. Found once for a kind, for every place together.
        /// </summary>
        /// <param name="placed">A place of the tree: the step asked about, the handler for its bound; null for a question of the run's own.</param>
        /// <param name="kind">The question's kind.</param>
        public FlowConfiguredAnswer? AnswerTo(Placed? placed, string kind)
        {
            ArgumentNullException.ThrowIfNull(kind);
            Work.Step();

            var own = _answers.TryGetValue(kind, out var workflow) ? new FlowConfiguredAnswer(workflow, "the orchestrator's answers") : null;

            if (placed is null)
            {
                return own;
            }

            if (placed.Step.Answers.TryGetValue(kind, out var nearest))
            {
                return new FlowConfiguredAnswer(nearest, $"step '{placed.Step.Name}'");
            }

            return placed.Parent is { } group ? _answersWithin.GetOrAdd(kind, Within)[group.Index] : own;

            FlowConfiguredAnswer?[] Within(string asked)
            {
                var within = new FlowConfiguredAnswer?[All.Count];

                // Each place after the one it is in.
                foreach (var place in Work.Each(All))
                {
                    within[place.Index] = place.Step.Use is { Own.Answers: { } governing } use && governing.TryGetValue(asked, out var answer) ? new(answer, $"the workflow '{use.Name}'")
                        : place.Step.Answers.TryGetValue(asked, out var written) ? new(written, $"group '{place.Step.Name}'")
                        : place.Parent is { } around ? within[around.Index]
                        : own;
                }

                return within;
            }
        }

        /// <summary>
        /// The policy that decides a failure of <paramref name="placed"/>, as the run reads it: the <c>onFailure</c> of the
        /// place that decides for it (<see cref="OnFailureOf"/>), read where that place writes it (<see cref="PolicyRead"/>);
        /// null where none is written, or what is written gives none.
        /// </summary>
        /// <param name="placed">A place of the tree.</param>
        public static string? PolicyOf(Placed placed)
            => OnFailureOf(placed) is { Step.OnFailure: { } written } writer ? PolicyRead(writer.Parent?.User, written) : null;

        /// <summary>
        /// The policy <paramref name="written"/>, an <c>onFailure</c>, is as the run reads it: as written where it names one,
        /// and where it reads a step-kind input of the used workflow its writer is a step of, what the use fills that input
        /// with (<see cref="InputRead"/>) where that is one of the policies; null where it is none.
        /// </summary>
        /// <param name="user">The step that uses the workflow the writer is a step of; null where it is of none.</param>
        /// <param name="written">The <c>onFailure</c>, as written.</param>
        public static string? PolicyRead(Placed? user, string written)
        {
            ArgumentNullException.ThrowIfNull(written);

            return !written.Contains('{') ? written
                : InputRead(user, written, FlowInput.StepKind, out var given) && given is not null && WorkflowStep.FailurePolicies.Contains(given, StringComparer.Ordinal) ? given
                : null;
        }

        /// <summary>
        /// Whether <paramref name="written"/>, a key of a step of a used workflow, is read whole from one of that workflow's
        /// inputs of <paramref name="kind"/> - <c>{input.&lt;name&gt;}</c> and nothing else - and what the use fills the input
        /// with: its with value, else the input's default, null where neither gives one. The one reading, as the file is
        /// read, of a key a step takes from its use: its <c>onFailure</c> and a handler's <c>then</c> from a step-kind input,
        /// the file it is asked with from a file-kind one.
        /// </summary>
        /// <param name="user">The step that uses the workflow; null where the key is of a step of none, which reads no input.</param>
        /// <param name="written">The key, as written.</param>
        /// <param name="kind">The kind of the input.</param>
        /// <param name="given">What fills it.</param>
        public static bool InputRead(Placed? user, string written, string kind, out string? given)
        {
            ArgumentNullException.ThrowIfNull(written);

            given = null;

            if (user is null
                || WorkflowExpressions.TemplateReads(written) is not [{ Root: "input", Names: [_, { } named] }]
                || !written.Equals($"{{input.{named}}}", StringComparison.Ordinal)
                || user.Input(named) is not { } input
                || input.Kind != kind)
            {
                return false;
            }

            given = user.Step.With.GetValueOrDefault(named) ?? input.Default;
            return true;
        }

        /// <summary>
        /// The step the <c>then</c> of <paramref name="handler"/> names - a sibling, or one beside a group around it, as
        /// <see cref="Resolve"/> finds it - as written, or as the use around the handler fills the step-kind input it is read
        /// from (<see cref="InputRead"/>), with the place beside it that holds the handler (<see cref="Holder"/>), none where
        /// the handler is declared beside it; null where it names none.
        /// </summary>
        /// <param name="handler">The handler's place.</param>
        public (Placed Step, Placed? Holder)? ThenOf(Placed handler)
        {
            ArgumentNullException.ThrowIfNull(handler);

            if (handler.Step.Then is not { } written)
            {
                return null;
            }

            var name = !written.Contains('{') ? written
                : InputRead(handler.Parent?.User, written, FlowInput.StepKind, out var given) ? given
                : null;

            return name is not null && Resolve(name, handler.Parent) is { } step ? (step, Holder(name, handler.Parent)) : null;
        }

        /// <summary>
        /// Every inner step that takes, by bare name, a name it can see from where it is - a step beside a group around
        /// it, or that group, declared before or after; for the recovery's steps, a step of the flow's top level - each
        /// with the step it hides, the nearest first, in the order the steps are declared. No shadowing: one name must say
        /// one thing wherever it is read. A name is seen by path, as a reader finds it (<see cref="Resolve(string, Placed?)"/>):
        /// what a step hides is what its name finds from around the group it is declared in, one look for each step.
        /// </summary>
        public IReadOnlyList<(Placed Step, Placed Shadowed)> Shadowings()
        {
            var shadowings = new List<(Placed Step, Placed Shadowed)>();

            foreach (var placed in Declared)
            {
                // A step's own siblings are its group's, and their uniqueness is another rule: what it may not take is a
                // name that already answers outside the group.
                if (placed.Parent is { } group && Resolve(placed.Name, group.Parent) is { } shadowed)
                {
                    shadowings.Add((placed, shadowed));
                }
            }

            return shadowings;
        }

        /// <summary>
        /// The place <paramref name="path"/>'s segments lead to, each found under the one before by <see cref="FirstUnder"/> -
        /// one a path names (<see cref="Placed.Named"/>) alone where <paramref name="named"/> - all of them where
        /// <paramref name="whole"/>, else as many as lead to one.
        /// </summary>
        private Placed? Walk(string path, bool whole, bool named)
        {
            Placed? at = null;
            var start = 0;

            while (start <= path.Length)
            {
                var dot = path.IndexOf('.', start);
                var end = dot < 0 ? path.Length : dot;
                if (FirstUnder(at, path[start..end]) is not { } next || (named && !next.Named))
                {
                    return whole ? null : at;
                }

                at = next;
                start = end + 1;
            }

            return at;
        }
    }
}
