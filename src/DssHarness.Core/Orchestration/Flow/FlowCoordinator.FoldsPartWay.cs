namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The folds of the run a session took up that ended part way through their write, a process killed among what ends one:
/// the main tree holds part of each until its step has gone again (<see cref="FlowResumeState.FoldsPartWay"/>). No step that
/// takes the main tree as it stands does so meanwhile, as its claims say - a commit, which would write that part into history
/// where another fold wrote the same path, a test, a leg's copy, the making of an agent: each waits for that step to end,
/// naming it, as it waits for a fold at work - however long that is, a question it asks a person among it - while every
/// other step goes on. Only while that step can go itself: where a plan update's hold, a run that ends or anything else holds
/// it, nothing waits for it, so nothing it waits for ever does. The step goes again as any a session took up does, its
/// attempt settling the fold before anything else.
/// </summary>
public sealed partial class FlowCoordinator
{
    /// <summary>What the steps that wait for the rest of such a fold are held under (<see cref="FlowHolds{TStep}"/>).</summary>
    private static readonly object FoldsPartWayHold = new();

    /// <summary>The steps whose fold ended part way, by instance: what the session took up, never added to.</summary>
    private IReadOnlyList<string> _foldsPartWay = [];

    /// <summary>The step the others wait for: the first whose fold ended part way, that is still to end and that nothing holds; null where none is, read before the steps are asked (<see cref="ReadTheFoldsPartWay"/>).</summary>
    private FlowInstance? _foldToEnd;

    /// <summary>
    /// Reads which step the others wait for now (<see cref="_foldToEnd"/>): where it turned, those that waited for the one
    /// before are asked again, and those ready that take the main tree. Costs the folds the session took up part way, and
    /// nothing where it took up none.
    /// </summary>
    private void ReadTheFoldsPartWay(PassHolds holds)
    {
        if (_foldsPartWay.Count == 0)
        {
            return;
        }

        var toEnd = _foldsPartWay
            .Select(StandingVisitOf)
            .FirstOrDefault(fold => fold is not null && !EndedForGood(fold) && (IsBeingMended(fold) || fold.State is FlowInstanceState.Running || (GateOf(fold) is null && (fold.WaitingQuestion is not null || HoldOf(fold, holds).Count == 0))));

        if (ReferenceEquals(toEnd, _foldToEnd))
        {
            return;
        }

        _foldToEnd = toEnd;
        _holds.Release(FoldsPartWayHold);

        foreach (var ready in Work.Each(_holds.Ready.Where(TakesTheMainTree).ToList()))
        {
            _holds.Track(ready, kept: true);
        }
    }

    /// <summary>What a raised group puts right, as it was asked first (<see cref="MendsOver"/>), by the group.</summary>
    private readonly Dictionary<FlowInstance, FlowMends> _mends = new(ReferenceEqualityComparer.Instance);

    /// <summary>A visit of a step that folds, with those before it (<see cref="VisitsBackFrom"/>), by the visit.</summary>
    private readonly Dictionary<FlowInstance, FlowVisitsBack> _visitsBack = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The steps that fold whose ending raised the groups <paramref name="instance"/> is a step of, from the nearest out, each by every
    /// visit of it so far, newest first: a fold one visit was cut off in is still what the next one's failure is over
    /// (<see cref="FlowStepRun.Mends"/>). It costs one look a start, however often the step was visited, and what it answers is
    /// gone over only by who asks it of a fold.
    /// </summary>
    private FlowMends MendsOf(FlowInstance instance)
        => instance.DeclaredScope is { } scope && RaisedGroupOf(scope) is { } group ? MendsOver(group) : FlowMends.None;

    /// <summary>What <paramref name="group"/> is there to put right, and what each raised group around it is: made once for a group, over what was made for those around it.</summary>
    private FlowMends MendsOver(FlowInstance group)
    {
        var unread = new Stack<FlowInstance>();
        var mends = FlowMends.None;

        for (var at = group; at is not null; at = at.DeclaredScope is { } around ? RaisedGroupOf(around) : null)
        {
            Work.Step();

            if (_mends.TryGetValue(at, out var known))
            {
                mends = known;
                break;
            }

            unread.Push(at);
        }

        while (unread.TryPop(out var at))
        {
            // Only a step that folds leaves part of a fold.
            if (at.RaisedBy is { } mended && FlowFoldEntry.Types.Contains(mended.Step.Type, StringComparer.Ordinal))
            {
                mends = new FlowMends(VisitsBackFrom(mended), mends);
            }

            _mends[at] = mends;
        }

        return mends;
    }

    /// <summary>The visits of the step <paramref name="visit"/> is one of, from it back to the first: each made once, over the one before it.</summary>
    private FlowVisitsBack VisitsBackFrom(FlowInstance visit)
    {
        var placed = _kept.PlacedIn(visit.DeclaredScope!, visit.Place);
        var unread = new Stack<FlowInstance>();
        FlowVisitsBack? back = null;

        for (var at = visit; at is not null && !_visitsBack.TryGetValue(at, out back); at = placed.JustBefore(at))
        {
            unread.Push(at);
        }

        while (unread.TryPop(out var at))
        {
            back = _visitsBack[at] = new FlowVisitsBack(at.Id, back);
        }

        return back!;
    }

    /// <summary>The visit of the step <paramref name="id"/> was one of that stands now: its fold's rest is written by that one, whichever visit was cut off.</summary>
    private FlowInstance? StandingVisitOf(string id)
        => _instances.GetValueOrDefault(id) is { } cut ? cut.DeclaredScope?.Members.GetValueOrDefault(cut.Step.Name) ?? cut : null;

    /// <summary>Whether what <paramref name="fold"/>'s failure raised is at work, after which its step goes again.</summary>
    private bool IsBeingMended(FlowInstance fold)
        => fold.State is FlowInstanceState.Failed && _kept.RaisedBy(fold).Any(raised => raised.State is FlowInstanceState.NotStarted or FlowInstanceState.Running or FlowInstanceState.Paused);

    private bool EndedForGood(FlowInstance fold)
        => fold.State is FlowInstanceState.Done or FlowInstanceState.Skipped or FlowInstanceState.NotRun || (fold.State is FlowInstanceState.Failed && !IsBeingMended(fold));

    /// <summary>Whether <paramref name="instance"/> takes the main tree as it stands: it claims it (<see cref="ClaimsOf(FlowInstance, List{object}?)"/>), save an agent's making that hands it nothing, a step whose own fold ended part way, and one that puts such a step's failure right.</summary>
    private bool TakesTheMainTree(FlowInstance instance)
        => instance.Step is not { Type: "create-agent", Empty: true }
            && !_foldsPartWay.Any(id => ReferenceEquals(StandingVisitOf(id), instance))
            && !MendsOf(instance).Any(_foldsPartWay.Contains)
            && ClaimsOf(instance).Any(claim => claim.Tree == FlowClaims.Main);
}
