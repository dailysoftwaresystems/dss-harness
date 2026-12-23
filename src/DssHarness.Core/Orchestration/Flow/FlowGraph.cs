using System.Runtime.CompilerServices;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Walks a workflow's declaration as a graph and finds its dependency cycles: every declared step a node, groups
/// included, the recovery's own steps among them, and an edge from each step to each step it waits for - for each
/// dependency, for a group's hold on each of its children, for the dependencies a child inherits from every group
/// around it, and for an <c>on</c>: a handler waits for its source's ending as a dependent waits for what it depends
/// on.
/// </summary>
/// <remarks>
/// <para>
/// Pure, and the codebase's first graph: nothing here reads a file, keeps a state or knows a run. The walk is an
/// iterative three-colour depth-first search in declaration order, so a cycle is reported as the path that closes
/// it, first-found first, and no stack is spent on a flow however deep.
/// </para>
/// <para>
/// Every edge runs from the waiter to what it waits for: a step to its dependency, a group to each child it does not
/// end before, a child to what its groups wait for, a handler to its source. Every name is found through
/// <see cref="FlowScope"/>, the one owner of where a name is, over its tree of placed steps: a dependency and a source
/// are a sibling of the step that names them, a child's inherited dependency a sibling of the group that declared it.
/// What a group's members inherit is one node of the graph's own, which each member waits for and which waits for the
/// group's dependencies and for what the group itself inherits: so a member draws one edge for all its groups' waits,
/// and the graph is linear in the steps however deep they nest. Such a node is no step, and a path the walk reports
/// names steps alone. A step's path is made only where a cycle is said. Whether a step waits for another is found for
/// every two steps by one walk of the graph (<see cref="WaitedFor(FlowScope.Tree)"/>, over <see cref="Reach{T}"/>), so a
/// check that asks it of every step, of one step waited for or of one of its own for each, is linear in the steps, their
/// waits and the runs their waits cross in, however deep they nest and however long a chain of them waits.
/// </para>
/// <para>
/// Declaration level is enough: an instance graph is a copy of an acyclic body, and a <c>repeat</c> is sequencing,
/// not an edge. <c>then</c> is no edge either - it is the one back edge the engine allows, drawn when a handler
/// ends and bounded by <c>maxVisits</c> - and what it may name is a rule of its own, checked beside this walk and
/// not by it. A name that finds no sibling, and a step that names itself, draw no edge here: the validator owns
/// those refusals ("depends on itself", "is raised by its own ending"), each said once, and this walk runs beside it
/// over files the reader accepted, whatever the validator will say of them - so nothing here throws and nothing here
/// refuses.
/// </para>
/// </remarks>
public static class FlowGraph
{
    /// <summary>The graph of each tree of placed steps, made the first time one asks and kept while the tree is.</summary>
    private static readonly ConditionalWeakTable<FlowScope.Tree, Graph> Graphs = new();

    /// <summary>What waits for each step of each tree (<see cref="WaitedFor(FlowScope.Tree)"/>), made the first time one asks and kept while the tree is.</summary>
    private static readonly ConditionalWeakTable<FlowScope.Tree, Waited> WaitedForEach = new();

    /// <summary>
    /// Finds the workflow's first dependency cycle, as the path that closes it - each node a step's path, a member's
    /// under its group's and a step of the recovery's under <see cref="FlowScope.Recovery"/>, joined in walk order -
    /// or <see langword="null"/> where the flow has none.
    /// </summary>
    /// <param name="definition">The workflow, as it was read.</param>
    public static IReadOnlyList<string>? FindCycle(WorkflowDefinition definition)
        => Of(FlowScope.Of(definition)).Cycle() is { } cycle ? [.. cycle.Select(step => step.Path)] : null;

    /// <summary>
    /// Whether <paramref name="waiter"/> waits for <paramref name="target"/> to end before it starts: through its
    /// dependencies and a handler's source - its own, and those of every group around it, which it starts within - and
    /// the children of a group it waits for, followed as far as they go.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="waiter">The step that would wait.</param>
    /// <param name="target">The step it would wait for.</param>
    public static bool WaitsOn(FlowScope.Tree tree, FlowScope.Placed waiter, FlowScope.Placed target) => WaitedFor(tree).By(waiter).For(target);

    /// <summary>
    /// What waits for each step of a definition (<see cref="WaitsOn"/>), made the first time one asks and kept while the tree
    /// is: the one answer of the rule, which <see cref="WaitsOn"/> asks - so however many pairs of steps are asked of, the
    /// graph is walked once.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    public static Waited WaitedFor(FlowScope.Tree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        return WaitedForEach.GetValue(tree, static placed => new Waited(placed, placed.Declared));
    }

    /// <summary>
    /// What waits for any of <paramref name="targets"/>, or for one of them, by the rule of <see cref="WaitedFor(FlowScope.Tree)"/>:
    /// to be asked of many waiters, so the graph is walked once for them all.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="targets">The steps waited for; a step of no place in the graph is waited for by nothing.</param>
    public static Waited WaitedFor(FlowScope.Tree tree, IEnumerable<FlowScope.Placed> targets)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(targets);

        return new Waited(tree, targets);
    }

    /// <summary>
    /// The steps that depend on <paramref name="dependency"/> directly - those whose own <c>dependsOn</c> names it, its
    /// siblings, each once, in declaration order - read once for a definition, as its graph is made, by the one reading of
    /// what a step depends on that draws its edges: so what a step's ending may set going is found by those steps alone.
    /// Neither what the members of a group that depends on it inherit is among them, nor a handler its ending raises.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="dependency">A step of it.</param>
    internal static IReadOnlyList<FlowScope.Placed> DependentsOf(FlowScope.Tree tree, FlowScope.Placed dependency)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(dependency);

        return Of(tree).NodeAt(dependency)?.Dependents ?? [];
    }

    /// <summary>
    /// The steps the ending of <paramref name="step"/> sets going: those that depend on it directly
    /// (<see cref="DependentsOf"/>), and the handlers it raises.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="step">A step of it.</param>
    internal static IEnumerable<FlowScope.Placed> FollowersOf(FlowScope.Tree tree, FlowScope.Placed step)
        => DependentsOf(tree, step).Concat(Of(tree).NodeAt(step)?.Raises ?? []);

    /// <summary>
    /// The steps beside <paramref name="placed"/> it waits for by its own declaration, in the order written: each it depends
    /// on (<see cref="DependenciesOf"/>), then the one whose ending raises it (<see cref="SourceOf"/>). What the edges between
    /// the members of one scope are drawn from, and all that orders what is inside two of them: a step waits for what is in
    /// another scope only as a group around it waits for a group around that (<see cref="WaitsOn"/>).
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="placed">The step that waits.</param>
    public static IEnumerable<FlowScope.Placed> WaitsBeside(FlowScope.Tree tree, FlowScope.Placed placed)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(placed);

        return SourceOf(tree, placed) is { } source ? DependenciesOf(tree, placed).Append(source) : DependenciesOf(tree, placed);
    }

    /// <summary>The steps beside <paramref name="placed"/> it depends on: none for itself, or for a name no step beside it has, which the validator refuses.</summary>
    private static IEnumerable<FlowScope.Placed> DependenciesOf(FlowScope.Tree tree, FlowScope.Placed placed)
        => placed.Step.DependsOn.Select(name => Beside(tree, placed, name)).OfType<FlowScope.Placed>();

    /// <summary>The step beside a handler <paramref name="placed"/> whose ending raises it, which it waits for as a dependent does; null for a step that is none, or names none.</summary>
    private static FlowScope.Placed? SourceOf(FlowScope.Tree tree, FlowScope.Placed placed)
        => placed.Step.On is { } raised ? Beside(tree, placed, raised.Step) : null;

    /// <summary>The step named <paramref name="name"/> beside <paramref name="placed"/>; null where none is, or it names itself.</summary>
    private static FlowScope.Placed? Beside(FlowScope.Tree tree, FlowScope.Placed placed, string name)
        => tree.SiblingOf(name, placed.Parent) is { } beside && !ReferenceEquals(beside.Same, placed.Same) ? beside : null;

    /// <summary>The graph of <paramref name="tree"/>, made once.</summary>
    private static Graph Of(FlowScope.Tree tree) => Graphs.GetValue(tree, static placed => new Graph(placed));

    /// <summary>
    /// What waits for each of a set of steps (<see cref="WaitedFor(FlowScope.Tree, IEnumerable{FlowScope.Placed})"/>): where
    /// every node of the graph leads, found as it is made (<see cref="Reach{T}"/>), and what each group's members wait for
    /// beyond it kept the first time a step inside it asks. Safe to ask from many threads.
    /// </summary>
    public sealed class Waited
    {
        private readonly FlowScope.Tree _tree;
        private readonly Graph _graph;

        /// <summary>The targets each node's edges lead to, however far along.</summary>
        private readonly Reach<Node> _reach;

        /// <summary>The targets a group, or one around it, waits for by what it waits for beyond its own members.</summary>
        private readonly Dictionary<FlowScope.Placed, Reached> _around = [];

        internal Waited(FlowScope.Tree tree, IEnumerable<FlowScope.Placed> targets)
        {
            _tree = tree;
            _graph = Of(tree);

            var asked = Work.Each(targets).Select(_graph.NodeAt).OfType<Node>().ToHashSet();

            _reach = new Reach<Node>(_graph.Nodes, node => node.Edges, asked.Contains);
        }

        /// <summary>Whether any target has a place in the graph, waited for or not.</summary>
        public bool Any => _reach.Asked > 0;

        /// <summary>
        /// What <paramref name="waiter"/> waits for among the targets, to end before it starts: through its own edges, and
        /// those of every group around it - which it starts within - save each group's edges to its own members, its siblings.
        /// </summary>
        /// <param name="waiter">The step that would wait.</param>
        public Waiting By(FlowScope.Placed waiter)
        {
            ArgumentNullException.ThrowIfNull(waiter);
            Work.Step();

            return new(this, _reach.From(_graph.NodeAt(waiter)), Around(waiter.Parent));
        }

        /// <summary>
        /// What the step a path written in the definition names waits for among the targets (<see cref="By"/>): a path no
        /// step is at waits for what the groups around where it would be wait for - those of the deepest place it names.
        /// </summary>
        /// <param name="waiter">The path of the step that would wait, as the definition writes it.</param>
        public Waiting At(string waiter)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(waiter);

            return _tree.FirstAt(waiter) is { } at ? By(at) : new(this, Reached.Nothing, Around(_tree.FirstAt(waiter, whole: false)));
        }

        /// <summary>The number <paramref name="target"/> is known by; 0 where it is no target, or has no place in the graph.</summary>
        internal int NumberOf(FlowScope.Placed target) => _reach.NumberOf(_graph.NodeAt(target));

        /// <summary>
        /// The targets <paramref name="group"/> or a group around it waits for by what it waits for beyond its own members:
        /// the groups out to the first one answered before are answered once each, from the outermost in. Nothing from the
        /// top level.
        /// </summary>
        private Reached Around(FlowScope.Placed? group)
        {
            lock (_around)
            {
                var unanswered = new List<FlowScope.Placed>();
                var waits = Reached.Nothing;

                for (var at = group; at is not null; at = at.Parent)
                {
                    Work.Step();

                    if (_around.TryGetValue(at, out var answered))
                    {
                        waits = answered;
                        break;
                    }

                    unanswered.Add(at);
                }

                for (var index = unanswered.Count - 1; index >= 0; index--)
                {
                    var at = unanswered[index];
                    var beyond = Work.Each(_graph.NodeAt(at)?.Edges ?? []).Where(waited => waited.Step is null || !at.Same.Owns(waited.Step));

                    waits = Reached.Together([waits, .. beyond.Select(_reach.Along)]);
                    _around[at] = waits;
                }

                return waits;
            }
        }
    }

    /// <summary>What one step waits for among the targets of a <see cref="Waited"/>: asked of any of them, or of one.</summary>
    public sealed class Waiting
    {
        private readonly Waited _waited;

        /// <summary>What the step's own edges lead to.</summary>
        private readonly Reached _own;

        /// <summary>What the groups around it wait for beyond their own members.</summary>
        private readonly Reached _around;

        internal Waiting(Waited waited, Reached own, Reached around)
        {
            _waited = waited;
            _own = own;
            _around = around;
        }

        /// <summary>Whether it waits for any target.</summary>
        public bool Any => _own.Any || _around.Any;

        /// <summary>Whether it waits for <paramref name="target"/>: one look.</summary>
        /// <param name="target">The step it would wait for; one that is no target is never said waited for.</param>
        public bool For(FlowScope.Placed target)
        {
            ArgumentNullException.ThrowIfNull(target);
            Work.Step();

            var number = _waited.NumberOf(target);

            return _own.Holds(number) || _around.Holds(number);
        }
    }

    /// <summary>One node: a step - the first declared at its path - or what a group's members inherit.</summary>
    private sealed class Node(FlowScope.Placed? step)
    {
        /// <summary>The step; <see langword="null"/> for what a group's members inherit.</summary>
        public FlowScope.Placed? Step { get; } = step;

        /// <summary>What it waits for, in the order drawn.</summary>
        public List<Node> Edges { get; } = [];

        /// <summary>The steps whose own dependencies name it, each once, in declaration order (<see cref="DependentsOf"/>).</summary>
        public List<FlowScope.Placed> Dependents { get; } = [];

        /// <summary>The handlers its ending raises, in declaration order (<see cref="FollowersOf"/>).</summary>
        public List<FlowScope.Placed> Raises { get; } = [];

        /// <summary>The steps its own dependencies name, so it is among the dependents of each once.</summary>
        public HashSet<Node> Named { get; } = [];

        /// <summary>Whether the walk has placed it in declaration order: a node a step waits for is made before its own turn.</summary>
        public bool Ordered { get; set; }

        /// <summary>What it already waits for, so an edge is drawn once.</summary>
        public HashSet<Node> Drawn { get; } = [];

        /// <summary>Adds an edge to <paramref name="target"/> where the node has none to it yet.</summary>
        public void Draw(Node target)
        {
            if (Drawn.Add(target))
            {
                Edges.Add(target);
            }
        }
    }

    /// <summary>
    /// The graph of one tree: every step a node, in declaration order - the flow's, each used workflow's recovery after
    /// the step that uses it, then the recovery's - with the edges from each to what it waits for.
    /// </summary>
    private sealed class Graph
    {
        /// <summary>Each step's node, by the first place declared at its path: steps that share a path share a node.</summary>
        private readonly Dictionary<FlowScope.Placed, Node> _nodes = [];

        /// <summary>The steps' nodes, in declaration order.</summary>
        private readonly List<Node> _order = [];

        /// <summary>Every node, the steps' and those of what a group's members inherit, in the order made.</summary>
        private readonly List<Node> _all = [];

        /// <summary>What the members of each group's declaration inherit, where they inherit anything.</summary>
        private readonly Dictionary<FlowScope.Placed, Node> _held = [];

        /// <summary>
        /// Places every step as a node - in walk order, a group before its members, so what a group's members inherit is
        /// made before any member asks - with the edges from it to what it waits for. Steps that share a name share a
        /// path, and so one node: a duplicate is the validator's to refuse, and the walk still answers over what was read,
        /// with the edges of every declaration of it.
        /// </summary>
        public Graph(FlowScope.Tree tree)
        {
            foreach (var placed in tree.Declared)
            {
                Work.Step();

                var node = NodeOf(placed);

                if (node.Ordered is false)
                {
                    node.Ordered = true;
                    _order.Add(node);
                }

                // A dependency is found where it was declared, among the siblings of the step that names it, and a child
                // inherits it as it was found there: never looked for again among the child's own siblings. The steps of
                // a recovery inherit nothing.
                var inherited = placed.Parent is { IsRecovery: false } around ? _held.GetValueOrDefault(around) : null;
                var own = Work.Each(DependenciesOf(tree, placed)).Select(NodeOf).ToList();

                if (inherited is not null)
                {
                    node.Draw(inherited);
                }

                foreach (var waited in own)
                {
                    node.Draw(waited);

                    if (node.Named.Add(waited))
                    {
                        waited.Dependents.Add(placed.Same);
                    }
                }

                // A handler waits for its source's ending, a sibling of its own, as a dependent waits for its dependency.
                if (SourceOf(tree, placed) is { } source)
                {
                    var raising = NodeOf(source);

                    node.Draw(raising);
                    raising.Raises.Add(placed.Same);
                }

                // A group holds each of its children: it does not end before they do.
                foreach (var child in placed.Members)
                {
                    node.Draw(NodeOf(child));
                }

                // What its members inherit: what it inherits, and its own dependencies.
                if (placed.Members.Count > 0 && (inherited is not null || own.Count > 0))
                {
                    var held = new Node(step: null);

                    _all.Add(held);

                    if (inherited is not null)
                    {
                        held.Draw(inherited);
                    }

                    foreach (var waited in own)
                    {
                        held.Draw(waited);
                    }

                    _held[placed] = held;
                }
            }
        }

        /// <summary>Every node, the steps' and those of what a group's members inherit.</summary>
        public IReadOnlyList<Node> Nodes => _all;

        /// <summary>The first dependency cycle, as the steps of the path that closes it, or <see langword="null"/>.</summary>
        public IReadOnlyList<FlowScope.Placed>? Cycle()
        {
            const byte white = 0, grey = 1, black = 2;

            var colour = new Dictionary<Node, byte>();

            foreach (var start in _order)
            {
                if (colour.GetValueOrDefault(start) != white)
                {
                    continue;
                }

                // The stack holds the path: a node and how far along its edges the walk is.
                var path = new Stack<(Node Node, int Next)>();
                colour[start] = grey;
                path.Push((start, 0));

                while (path.Count > 0)
                {
                    var top = path.Peek();

                    if (top.Next >= top.Node.Edges.Count)
                    {
                        colour[top.Node] = black;
                        path.Pop();
                        continue;
                    }

                    // One step for each edge, each walked once: the work is the edges, as many as the steps' own waits.
                    Work.Step();

                    var along = top.Node.Edges[top.Next];
                    path.Pop();
                    path.Push((top.Node, top.Next + 1));

                    switch (colour.GetValueOrDefault(along))
                    {
                        case white:
                            colour[along] = grey;
                            path.Push((along, 0));
                            break;
                        case grey:
                            // The path from the first sighting of the node closed: report it, closed, by its steps. The
                            // stack says its newest first, so the path is read from its oldest; a node of what members
                            // inherit stands for the steps it leads to, so a path closed at one closes at the first of them.
                            var walked = path.Select(frame => frame.Node).Reverse().SkipWhile(node => !ReferenceEquals(node, along));
                            var closed = walked.Where(node => node.Step is not null).Select(node => node.Step!).ToList();

                            closed.Add(along.Step ?? closed[0]);
                            return closed;
                        default:
                            break;
                    }
                }
            }

            return null;
        }

        /// <summary>The node of <paramref name="placed"/>'s path - the first declared at it - or none for a place the graph holds no step at.</summary>
        public Node? NodeAt(FlowScope.Placed placed) => _nodes.GetValueOrDefault(placed.Same);

        /// <summary>The node of <paramref name="placed"/>'s path, made where it has none yet.</summary>
        private Node NodeOf(FlowScope.Placed placed)
        {
            if (!_nodes.TryGetValue(placed.Same, out var node))
            {
                node = new Node(placed.Same);
                _nodes[placed.Same] = node;
                _all.Add(node);
            }

            return node;
        }
    }
}
