namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a redirect sends the run back over: the step it goes to, and every step of that step's scope that depends on it,
/// directly or through others - a group with all that is in it. A handler is never among them, for its next visit is made
/// when it is next raised, and neither is a step that runs in the always phase, which runs once in a session and is
/// never gone back to. The one rule the engine resets by - a handler's <c>then</c>, and the recovery sending the run back
/// to the step it took - and the facts of a run count what a redirect can make again by.
/// </summary>
internal static class FlowResets
{
    /// <summary>
    /// The declarations of one scope a redirect to <paramref name="target"/> resets, in the order the engine collects
    /// them: the target first, then each step that depends on one already collected, depth first - none where a group
    /// around the scope says <c>always</c> (<see cref="IsReset"/>). Which steps depend on each is read once, before
    /// (<see cref="Dependents"/>), for every redirect of the scope, and the walk keeps a stack of its own, so the work is
    /// the steps reset and what depends on them, never the scope's every step, however long a chain of them is.
    /// </summary>
    /// <param name="dependents">The steps that depend on each step of the scope, by its name.</param>
    /// <param name="target">The step the redirect goes to, one of the scope's.</param>
    /// <param name="alwaysAround">Whether a group around the scope says <c>always</c>, which makes every step of it one that runs in the always phase.</param>
    internal static IReadOnlyList<WorkflowStep> Of(ILookup<string, WorkflowStep> dependents, WorkflowStep target, bool alwaysAround)
    {
        ArgumentNullException.ThrowIfNull(dependents);
        ArgumentNullException.ThrowIfNull(target);

        var set = new List<WorkflowStep>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<WorkflowStep>([target]);

        while (pending.TryPop(out var declaration))
        {
            Work.Step();

            if (!IsReset(declaration, alwaysAround) || !names.Add(declaration.Name))
            {
                continue;
            }

            set.Add(declaration);

            // The last pushed first, so the first declared is collected next, with all that depends on it, before the next.
            foreach (var dependent in dependents[declaration.Name].Reverse())
            {
                pending.Push(dependent);
            }
        }

        return set;
    }

    /// <summary>
    /// Whether a redirect ever resets <paramref name="step"/>: never a handler, nor a step that says <c>always</c> or is
    /// declared in a scope a group around which says it. The one rule of it, which what one redirect resets
    /// (<see cref="Of"/>) and what each of a scope's resets (<see cref="FlowScopeResets"/>) both read.
    /// </summary>
    /// <param name="step">A step, as it is declared.</param>
    /// <param name="alwaysAround">Whether a group around the scope that declares it says <c>always</c>.</param>
    internal static bool IsReset(WorkflowStep step, bool alwaysAround) => !alwaysAround && step.On is null && step.Always != true;

    /// <summary>
    /// The steps of one scope that depend on each step of it, by the name their <c>dependsOn</c> says, each once for a name,
    /// in the order they are declared: one step of the work for each of them and each name.
    /// </summary>
    /// <typeparam name="T">What stands for a step.</typeparam>
    /// <param name="declared">The scope's steps.</param>
    /// <param name="step">The step as it is declared.</param>
    internal static ILookup<string, T> Dependents<T>(IEnumerable<T> declared, Func<T, WorkflowStep> step)
        => Work.Each(declared)
            .SelectMany(dependent => Work.Each(step(dependent).DependsOn).Distinct(StringComparer.Ordinal).Select(name => (Name: name, Step: dependent)))
            .ToLookup(waiting => waiting.Name, waiting => waiting.Step, StringComparer.Ordinal);
}

/// <summary>
/// What a redirect to each step of one scope resets, by the one rule of it (<see cref="FlowResets"/>), for a reader that asks
/// it of one step after another: found for them all in one walk of what depends on what (<see cref="Reach{T}"/>), so what one
/// redirect resets is weighed, or asked whether it holds a step, without being listed - and in another, made where it is
/// asked, what each step waits for.
/// </summary>
internal sealed class FlowScopeResets
{
    private readonly FlowScope.Placed[] _reset;
    private readonly ILookup<string, FlowScope.Placed> _dependents;
    private readonly Reach<FlowScope.Placed> _reach;
    private Reach<FlowScope.Placed>? _waits;

    /// <param name="members">The steps the scope declares.</param>
    /// <param name="alwaysAround">Whether the scope or a group around it says <c>always</c>, which nothing resets a step of.</param>
    public FlowScopeResets(IReadOnlyList<FlowScope.Placed> members, bool alwaysAround)
    {
        _reset = [.. members.Where(member => FlowResets.IsReset(member.Step, alwaysAround))];
        _dependents = FlowResets.Dependents(_reset, static member => member.Step);
        _reach = new Reach<FlowScope.Placed>(_reset, Next, static _ => true);
    }

    /// <summary>The steps of the scope a redirect can reset, in the order they are declared.</summary>
    public IReadOnlyList<FlowScope.Placed> Steps => _reset;

    /// <summary>How many steps of the scope a redirect can reset.</summary>
    public int Count => _reach.Asked;

    /// <summary>The number <paramref name="member"/> is known by in what a redirect resets (<see cref="Of"/>), from 1; 0 where none resets it.</summary>
    /// <param name="member">A step of the scope, or another, which no redirect of the scope resets.</param>
    public int NumberOf(FlowScope.Placed member) => _reach.NumberOf(member);

    /// <summary>The steps a reset of <paramref name="member"/> resets next, each depending on it, in the order they are declared.</summary>
    /// <param name="member">A step of the scope a redirect resets.</param>
    public IEnumerable<FlowScope.Placed> Next(FlowScope.Placed member) => _dependents[member.Name];

    /// <summary>The numbers of every step a redirect to <paramref name="target"/> resets, itself among them; nothing where it resets none.</summary>
    /// <param name="target">The step the redirect goes to.</param>
    public Reached Of(FlowScope.Placed target) => _reach.NumberOf(target) == 0 ? Reached.Nothing : _reach.Along(target);

    /// <summary>The steps <paramref name="member"/> waits for, directly or through others, by the numbers of <see cref="NumberWaitedFor"/>: each has ended before a visit of it begins.</summary>
    /// <param name="member">A step of the scope a redirect resets.</param>
    public Reached WaitsFor(FlowScope.Placed member) => Waits.From(member);

    /// <summary>The number <paramref name="member"/> is known by in what a step waits for (<see cref="WaitsFor"/>), from 1; 0 where no redirect resets it.</summary>
    /// <param name="member">A step of the scope, or another.</param>
    public int NumberWaitedFor(FlowScope.Placed member) => Waits.NumberOf(member);

    /// <summary>What each step waits for, walked once, the first time it is asked.</summary>
    private Reach<FlowScope.Placed> Waits
    {
        get
        {
            if (_waits is null)
            {
                var named = Work.Each(_reset).ToLookup(step => step.Name, StringComparer.Ordinal);

                _waits = new Reach<FlowScope.Placed>(_reset, step => Work.Each(step.Step.DependsOn).Distinct(StringComparer.Ordinal).SelectMany(name => named[name]), static _ => true);
            }

            return _waits;
        }
    }
}
