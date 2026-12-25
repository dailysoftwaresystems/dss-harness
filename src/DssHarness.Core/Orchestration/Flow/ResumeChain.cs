namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The chain of work a reason step goes on with (<c>resume</c>): the step at its root - the one that began the work,
/// whose agent definition, client, tier, model, <c>writes</c> and <c>search</c> every step that goes on with it inherits,
/// naming none of them itself - found as the engine finds the step a resume names: a reason step of the step's own scope or
/// one around it, through each resume in turn. The one owner of the walk, which the reason step's runner and the
/// definition's check both ask, so that what a step is checked as is what it runs as.
/// </summary>
public static class ResumeChain
{
    /// <summary>
    /// The step at the root of <paramref name="step"/>'s chain: <paramref name="step"/> itself where it begins its own
    /// work - it names no resume, or names itself, inside a repeat or on a later visit - and else the step the chain ends
    /// at. A resume that names no reason step of an enclosing scope, and a ring of resumes, both of which the
    /// definition's check refuses, end the walk where they stand.
    /// </summary>
    /// <param name="definition">The workflow the step is declared in.</param>
    /// <param name="placed">The step among the definition's placed steps; null for one of no place in it, whose resume is read at the flow's top level.</param>
    /// <param name="step">The step, as declared there.</param>
    public static WorkflowStep Root(WorkflowDefinition definition, FlowScope.Placed? placed, WorkflowStep step)
        => Walked(FlowScope.Of(definition), placed, step) is [.., var root] ? root.Step : step;

    /// <summary>
    /// The step at the root of the chain of the step <paramref name="placed"/>, the one <see cref="Root"/> walks to: found
    /// for every step of the tree the first time one is asked (<see cref="RootsOf"/>), and no path is made.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="placed">The step, placed in <paramref name="tree"/>.</param>
    public static WorkflowStep RootOf(FlowScope.Tree tree, FlowScope.Placed placed)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(placed);

        return Roots.GetValue(tree, RootsOf).GetValueOrDefault(placed, placed.Step);
    }

    /// <summary>The root of the chain of each placed step that goes on with another's work (<see cref="RootOf"/>), for each tree.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FlowScope.Tree, Dictionary<FlowScope.Placed, WorkflowStep>> Roots = new();

    /// <summary>
    /// The root of the chain of each step of <paramref name="tree"/> that goes on with another's work - where the walk of
    /// <see cref="Root"/> from that step ends - with every step met once, however many go on with one work: from each step
    /// gone on with that itself goes on with none, back to every step whose chain ends at it. A ring, which the definition's
    /// check refuses, ends the chain of each of its steps at the one before it on the ring, and of a step outside it at the
    /// one before where the chain enters it, so each step of a ring is walked back from too. And a step no name finds - a
    /// later one of an earlier's name, refused as well - whose chain comes to the step a name finds at its own path ends at
    /// the one before that, as at a step met again.
    /// </summary>
    private static Dictionary<FlowScope.Placed, WorkflowStep> RootsOf(FlowScope.Tree tree)
    {
        var (next, goingOn) = Links.GetValue(tree, LinksOf);
        var rings = RingsOf(next);
        var roots = new Dictionary<FlowScope.Placed, WorkflowStep>(ReferenceEqualityComparer.Instance);

        foreach (var end in goingOn.Keys.Where(step => !next.ContainsKey(step) || rings.ContainsKey(step)))
        {
            // The steps from this end back to the one the walk is at, and where each stands among them.
            var chain = new List<FlowScope.Placed>();
            var standing = new Dictionary<FlowScope.Placed, int>(ReferenceEqualityComparer.Instance);
            var open = new Stack<(FlowScope.Placed Step, int Next)>();

            open.Push((end, 0));

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (at.Next == 0)
                {
                    standing[at.Step] = chain.Count;
                    chain.Add(at.Step);

                    if (next.ContainsKey(at.Step))
                    {
                        roots[at.Step] = RootAt(at.Step, chain, standing);
                    }
                }

                if (!goingOn.TryGetValue(at.Step, out var going) || at.Next >= going.Count)
                {
                    standing.Remove(at.Step);
                    chain.RemoveAt(chain.Count - 1);
                    continue;
                }

                open.Push(at with { Next = at.Next + 1 });

                // The step of a ring that goes on with this one is walked back from in its own turn.
                if (!rings.ContainsKey(going[at.Next]))
                {
                    open.Push((going[at.Next], 0));
                }
            }
        }

        return roots;

        WorkflowStep RootAt(FlowScope.Placed placed, List<FlowScope.Placed> chain, Dictionary<FlowScope.Placed, int> standing)
        {
            var ring = rings.TryGetValue(chain[0], out var ringed) ? ringed : default;

            if (tree.Member(placed.Name, placed.Parent) is { } found && !ReferenceEquals(found, placed))
            {
                if (standing.TryGetValue(found, out var met))
                {
                    return chain[met + 1].Step;
                }

                if (rings.TryGetValue(found, out var same) && ReferenceEquals(same.First, ring.First))
                {
                    return same.Before.Step;
                }
            }

            return (ring.Before ?? chain[0]).Step;
        }
    }

    /// <summary>The links of the chains of each tree (<see cref="LinksOf"/>), read the first time one is asked for.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FlowScope.Tree, LinksRead> Links = new();

    /// <summary>The step each step of a tree goes on with, and the steps that go on with each.</summary>
    private sealed record LinksRead(Dictionary<FlowScope.Placed, FlowScope.Placed> Next, Dictionary<FlowScope.Placed, List<FlowScope.Placed>> GoingOn);

    /// <summary>Every link of the chains of <paramref name="tree"/> (<see cref="NextOf"/>), read both ways in one walk of its steps.</summary>
    private static LinksRead LinksOf(FlowScope.Tree tree)
    {
        var links = new LinksRead(new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));

        foreach (var placed in tree.Declared)
        {
            Work.Step();

            if (NextOf(tree, placed.Parent, placed.Step) is { } found)
            {
                links.Next[placed] = found;
                (links.GoingOn.TryGetValue(found, out var held) ? held : links.GoingOn[found] = []).Add(placed);
            }
        }

        return links;
    }

    /// <summary>The step whose work <paramref name="placed"/> goes on with, the next of its chain; null where it begins its own.</summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="placed">A step of it.</param>
    public static FlowScope.Placed? Next(FlowScope.Tree tree, FlowScope.Placed placed)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(placed);

        return Links.GetValue(tree, LinksOf).Next.GetValueOrDefault(placed);
    }

    /// <summary>
    /// Each declared reason step that goes on with the work of <paramref name="maker"/>, at any remove - <paramref name="maker"/>
    /// too, where it goes on with any - each once, in no order a caller may stand on: found back along the links, so the
    /// work is the steps it answers, however long a chain of them is.
    /// </summary>
    /// <param name="tree">The definition's placed steps.</param>
    /// <param name="maker">A step of it.</param>
    public static IReadOnlyList<FlowScope.Placed> GoingOnWith(FlowScope.Tree tree, FlowScope.Placed maker)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(maker);

        var goingOn = Links.GetValue(tree, LinksOf).GoingOn;
        var met = new HashSet<FlowScope.Placed>(ReferenceEqualityComparer.Instance) { maker };
        var found = new List<FlowScope.Placed> { maker };

        for (var at = 0; at < found.Count; at++)
        {
            found.AddRange(Work.Each(goingOn.GetValueOrDefault(found[at]) ?? []).Where(met.Add));
        }

        return [.. found.Where(step => step.Step is { Type: "reason", Resume: not null })];
    }

    /// <summary>
    /// Each step on a ring of resumes, among the steps <paramref name="next"/> says the next of, with the step of the ring
    /// that goes on with it and the first of the ring the walk met, the same for all of its steps.
    /// </summary>
    private static Dictionary<FlowScope.Placed, (FlowScope.Placed Before, FlowScope.Placed First)> RingsOf(Dictionary<FlowScope.Placed, FlowScope.Placed> next)
    {
        var rings = new Dictionary<FlowScope.Placed, (FlowScope.Placed Before, FlowScope.Placed First)>(ReferenceEqualityComparer.Instance);
        var met = new Dictionary<FlowScope.Placed, FlowScope.Placed>(ReferenceEqualityComparer.Instance);

        foreach (var start in next.Keys)
        {
            var at = start;

            // As far as the chain goes, or a step met before: in this same walk, it is the first met of a ring.
            while (at is not null && met.TryAdd(at, start))
            {
                Work.Step();
                at = next.GetValueOrDefault(at);
            }

            if (at is null || !ReferenceEquals(met[at], start))
            {
                continue;
            }

            var one = at;

            do
            {
                Work.Step();

                var after = next[one];

                rings[after] = (one, at);
                one = after;
            }
            while (!ReferenceEquals(one, at));
        }

        return rings;
    }

    /// <summary>
    /// Every step of the chain of the step <paramref name="placed"/>, itself first and the step at its root last: each step
    /// whose work its answer goes on with, so that a read of any one's latest output reads this step's answer once it is the
    /// newest of that work. Walked as <see cref="Root"/> walks it.
    /// </summary>
    /// <param name="definition">The workflow the step is declared in.</param>
    /// <param name="placed">The step among the definition's placed steps.</param>
    public static IReadOnlyList<FlowScope.Placed> Of(WorkflowDefinition definition, FlowScope.Placed placed)
    {
        ArgumentNullException.ThrowIfNull(placed);

        return [placed, .. Walked(FlowScope.Of(definition), placed, placed.Step)];
    }

    /// <summary>
    /// The walk of one chain: each step gone on with from <paramref name="step"/>, declared at <paramref name="placed"/>
    /// where the tree holds it, until one begins its own work, a step met again ending it.
    /// </summary>
    private static List<FlowScope.Placed> Walked(FlowScope.Tree tree, FlowScope.Placed? placed, WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        var scope = placed?.Parent;
        var walked = new List<FlowScope.Placed>();
        var seen = new HashSet<FlowScope.Placed>();

        if (placed is not null)
        {
            seen.Add(placed.Same);
        }

        while (NextOf(tree, scope, step) is { } found && seen.Add(found.Same))
        {
            (scope, step) = (found.Parent, found.Step);
            walked.Add(found);
        }

        return walked;
    }

    /// <summary>
    /// The step whose work <paramref name="step"/>, declared in <paramref name="scope"/>, goes on with: the reason step its
    /// resume names, as the tree finds it (<see cref="FlowScope.Tree.ReasonStepNamed"/>), or <see langword="null"/> where it
    /// begins its own work - it names none, or itself - or names none it sees. The one reading of a link of the chain.
    /// </summary>
    private static FlowScope.Placed? NextOf(FlowScope.Tree tree, FlowScope.Placed? scope, WorkflowStep step)
        => step.Resume is { } name && !ResumesItself(step) ? tree.ReasonStepNamed(name, scope) : null;

    /// <summary>
    /// Whether <paramref name="step"/> names itself in its <c>resume</c>: a later visit of it - inside a repeat, or drawn
    /// again - goes on with an earlier one's work, and it begins its own work at its first. The one owner of "resumes
    /// itself", which the chain's walk, the definition's check, the engine's reading of a step's latest answer and whether a
    /// step makes its own agent all ask. A visit of a step can go on with another of its own only so: a resume that reaches
    /// the step again through others is a ring, which the definition's check refuses.
    /// </summary>
    /// <param name="step">The step, as declared.</param>
    public static bool ResumesItself(WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return string.Equals(step.Resume, step.Name, StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether a later step's conversation can go on with the work of the step <paramref name="placed"/>: the step
    /// resumes itself, so a later visit of it goes on with this one, or a reason step of the definition names it in its
    /// resume, found as the engine finds the step a resume names. Where none can, a visit of the step that is done is the
    /// last conversation of its work.
    /// </summary>
    /// <param name="definition">The workflow the step is declared in.</param>
    /// <param name="placed">The step among the definition's placed steps; null for one of no place in it, which no resume names.</param>
    /// <param name="step">The step, as declared there.</param>
    public static bool GoneOnWith(WorkflowDefinition definition, FlowScope.Placed? placed, WorkflowStep step)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(step);

        if (ResumesItself(step))
        {
            return true;
        }

        if (placed is null)
        {
            return false;
        }

        var tree = FlowScope.Of(definition);

        foreach (var declared in tree.Declared)
        {
            if (declared.Step.Resume is { } name
                && !ReferenceEquals(declared.Same, placed.Same)
                && tree.ReasonStepNamed(name, declared.Parent) is { } named
                && ReferenceEquals(named.Same, placed.Same))
            {
                return true;
            }
        }

        return false;
    }
}
