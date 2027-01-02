namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// How many visits of the recovery were made, and how many answers a configuration gave at its bound, for what each is counted
/// for (<see cref="RecoveryOf"/>): told of each as it is made, and of each the records hold as a session takes the run up, so
/// every engine counts the same.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The visits of the recovery made and the answers configured at its bound, each by what asked for it.</summary>
    private readonly RecoveryCounts _recoveryCounts = new();

    /// <summary>What was spent on what the recovery takes: its visits, and the answers a configuration gave at its bound.</summary>
    /// <param name="Visits">The visits made.</param>
    /// <param name="Answers">The answers given.</param>
    private readonly record struct RecoverySpent(int Visits, int Answers)
    {
        /// <summary>This and <paramref name="more"/>.</summary>
        public RecoverySpent And(RecoverySpent more) => new(Visits + more.Visits, Answers + more.Answers);

        /// <summary>This without <paramref name="less"/>.</summary>
        public RecoverySpent Without(RecoverySpent less) => new(Visits - less.Visits, Answers - less.Answers);
    }

    /// <summary>
    /// What was spent where what <paramref name="source"/> asks of the recovery is counted (<see cref="RecoveryOf"/>). Of an issue met
    /// after its fix: all that every triage that met it so spent, whatever each was counted for as it did - a triage counted on its own
    /// till a later one said its issue was fixed before among them - with the one fix that did not hold as the first visit.
    /// </summary>
    /// <param name="source">The failed step, or the triage that sent its issue to fix.</param>
    private RecoverySpent SpentOn(FlowInstance source)
    {
        var (_, issue, key) = RecoveryOf(source);

        return key.Issue is null
            ? _recoveryCounts.Of(source, key)
            : _recoveryCounts.OfIssue(key, IssueFirstFixedIn(CountedIssueOf(source, issue!))!.Value).And(new(Visits: 1, Answers: 0));
    }

    /// <summary>Counts <paramref name="spent"/> for what <paramref name="source"/> asked of the recovery.</summary>
    /// <param name="source">The failed step, or the triage that sent its issue to fix.</param>
    /// <param name="spent">What was spent.</param>
    private void SpendOn(FlowInstance source, RecoverySpent spent)
    {
        var scope = (source.DeclaredScope ?? _top).Id;
        _recoveryCounts.Add(source, IssueSentToFix(source) is { } issue ? new(scope, Issue: CountedIssueOf(source, issue).Key()) : new(scope, Failed: source.Place), spent);
    }

    /// <summary>
    /// Leaves the visits <paramref name="triage"/> asked for till now out of what its fix is counted by: they built the workaround of its
    /// issue, whose solution was never tried. Those of every other triage of the issue stand, as a session that takes the run up counts
    /// them (<see cref="IsOfTheWorkaround"/>).
    /// </summary>
    /// <param name="triage">The triage, whose solution is to be built in the place of its workaround.</param>
    private void LeaveOutTheWorkaroundOf(FlowInstance triage) => SpendOn(triage, new(-_recoveryCounts.Of(triage).Visits, 0));

    /// <summary>
    /// Where in the run's own order <paramref name="issue"/> was first fixed: the first end of a visit, done, that fixes it, for a triage
    /// of it or for the issue one joined or repeats (<see cref="MetAfterItsFix"/>). Null where none was.
    /// </summary>
    /// <param name="issue">The issue, as a step reported it.</param>
    private long? IssueFirstFixedIn(FlowPreExistingReport issue)
    {
        var own = _kept.FixedIssue(issue).Oldest.FirstOrDefault()?.EndedIn;
        var named = NamedFixesOf(issue.Key()).FirstDone.Oldest.FirstOrDefault() is { } naming ? _namedFixes.FirstDoneOf(naming) : (long?)null;
        return own is { } first && named is { } other ? Math.Min(first, other) : own ?? named;
    }

    /// <summary>
    /// What <paramref name="made"/>, an instance just made, stands behind (<see cref="FlowInstance.Behind"/>): the most of what it is made of - the
    /// group it is in; what raised it, a visit of the recovery one more than that; and the visit before it, which what sent the run back
    /// left standing behind that (<see cref="StandBehind"/>). A visit of the recovery alone adds to it and nothing takes from it, so what is raised or drawn anew,
    /// however often and by whatever count of its own, never begins at none again. Each reads its own record: one look an instance.
    /// </summary>
    /// <param name="made">The instance, with what raised it.</param>
    /// <param name="scope">The scope it was made in, or is of.</param>
    /// <param name="member">Whether it is a member of that scope; one item or iteration of a loop otherwise.</param>
    private FlowFixesBehind? FixesBehind(FlowInstance made, Scope scope, bool member)
    {
        if (made is { IsRecoveryVisit: true, RaisedBy: { } source })
        {
            // Of its source alone, which is in the scope it is made in: so what they were made for is read back from one to the one before, each of them once.
            return new((source.Behind?.Count ?? 0) + 1, made.Id, AnswersAlong(source), source.Behind?.Last);
        }

        // A work item visited again for a plan update stands behind what the one in whose place it is did, whoever raised the update.
        var around = member ? scope.OwnGroupInstance?.Behind : More(scope.LoopOf?.Behind, scope.AgainOf?.OwnGroupInstance?.Behind);

        // Every triage of the run is a visit of one step, and each is of the step that reported its issue alone.
        var most = More(More(around, made.RaisedBy?.Behind), IsTriage(made) ? null : VisitBefore(made)?.Behind);
        return most is { Before: not null } ? most with { Before = null } : most;
    }

    /// <summary>The one of two that counts more, with the most answers either was given.</summary>
    private static FlowFixesBehind? More(FlowFixesBehind? one, FlowFixesBehind? other)
        => one is null || other is null ? one ?? other
            : (other.Count > one.Count ? other : one) is var most && Math.Max(one.Answers, other.Answers) is var answers && most.Answers == answers ? most
            : most with { Answers = answers };

    /// <summary>
    /// How many answers a configuration gave at the bound for <paramref name="source"/> and for the visits it stands behind: so one that says how often it is given
    /// is given no more often where each of them is for another issue, whose own count begins at none. Of the source, what it was given itself: what an earlier visit of its step was is with those.
    /// </summary>
    private int AnswersAlong(FlowInstance source)
        => (source.Behind?.Answers ?? 0) + _recoveryCounts.Of(source).Answers;

    /// <summary>
    /// Has <paramref name="left"/>, which the run is sent back to run again, stand behind what <paramref name="by"/> does, which sends it: so its next visit does
    /// (<see cref="FixesBehind"/>). Written by who leaves it, with all else that leaving it says: a process that ends before that finds it not left, and leaves it anew. A visit
    /// of the recovery stands where it was made, for the ones after it are read of it.
    /// </summary>
    private static void StandBehind(FlowInstance left, FlowInstance by)
    {
        if (!left.IsRecoveryVisit)
        {
            left.Behind = More(left.Behind, by.Behind is { Before: not null } last ? last with { Before = null } : by.Behind);
        }
    }

    /// <summary>What the visits of the recovery <paramref name="behind"/> counts were made for, the first of them first.</summary>
    private string WhatWasFixedBehind(FlowFixesBehind behind)
    {
        var fixedFor = new Stack<string>();

        for (var at = behind.Last; at is not null && _instances.GetValueOrDefault(at) is { RaisedBy: { } source } fix; at = fix.Behind?.Before)
        {
            Work.Step();
            fixedFor.Push(SentFor(source).Issue is { } issue ? $"'{issue.Title}'" : $"the failure of '{source.Spelling}'");
        }

        return string.Join(", then ", fixedFor);
    }

    /// <summary>
    /// What was spent by each source, and for each issue by those of its triages that met it after its first fix. Those are told by where
    /// the attempt that reported each began (<see cref="FlowInstance.IssueMetIn"/>), which never changes, so as an issue is found fixed at
    /// another point only the triages between the two points are counted anew: a look costs what turned, never the triages of the issue.
    /// </summary>
    private sealed class RecoveryCounts
    {
        private readonly Dictionary<FlowInstance, RecoverySpent> _bySource = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<RecoveryCount, RecoverySpent> _byFailure = [];
        private readonly Dictionary<RecoveryCount, AtIssue> _byIssue = [];

        /// <summary>What <paramref name="source"/> alone spent: a triage, or one visit of a step that failed.</summary>
        public RecoverySpent Of(FlowInstance source) => _bySource.GetValueOrDefault(source);

        /// <summary>What <paramref name="source"/> spent, counted at <paramref name="key"/>: its own, or that of every failure of its step in its scope.</summary>
        public RecoverySpent Of(FlowInstance source, RecoveryCount key) => key.Failed is null ? Of(source) : _byFailure.GetValueOrDefault(key);

        /// <summary>What the triages of the issue at <paramref name="key"/> spent whose report's attempt began after <paramref name="fixedIn"/>.</summary>
        public RecoverySpent OfIssue(RecoveryCount key, long fixedIn) => _byIssue.TryGetValue(key, out var at) ? at.MetAfter(fixedIn, this) : default;

        /// <summary>Counts <paramref name="spent"/> for <paramref name="source"/>, at <paramref name="key"/>: a failure's, or its issue's.</summary>
        public void Add(FlowInstance source, RecoveryCount key, RecoverySpent spent)
        {
            Core.Work.Step();
            _bySource[source] = Of(source).And(spent);

            if (key.Failed is not null)
            {
                _byFailure[key] = _byFailure.GetValueOrDefault(key).And(spent);
                return;
            }

            if (!_byIssue.TryGetValue(key, out var at))
            {
                _byIssue[key] = at = new();
            }

            at.Add(source, spent);
        }

        /// <summary>The triages of one issue that spent anything, by where the attempt that reported each began, and what those past one point spent.</summary>
        private sealed class AtIssue
        {
            private static readonly Comparer<(long ReportedIn, long MadeAt, FlowInstance? Triage)> ByReport = Comparer<(long ReportedIn, long MadeAt, FlowInstance? Triage)>.Create(static (one, other) =>
                one.ReportedIn.CompareTo(other.ReportedIn) is var reported and not 0 ? reported : one.MadeAt.CompareTo(other.MadeAt));

            private readonly SortedSet<(long ReportedIn, long MadeAt, FlowInstance? Triage)> _triages = new(ByReport);
            private long _from = long.MaxValue;
            private RecoverySpent _after;

            public void Add(FlowInstance triage, RecoverySpent spent)
            {
                _ = _triages.Add((triage.IssueMetIn, triage.MadeAt, triage));

                if (triage.IssueMetIn > _from)
                {
                    _after = _after.And(spent);
                }
            }

            public RecoverySpent MetAfter(long from, RecoveryCounts counts)
            {
                Core.Work.Step();

                if (from != _from)
                {
                    var (low, high) = (Math.Min(from, _from), Math.Max(from, _from));

                    foreach (var (_, _, triage) in Core.Work.Each(_triages.GetViewBetween((low + 1, long.MinValue, null), (high, long.MaxValue, null))))
                    {
                        _after = from < _from ? _after.And(counts.Of(triage!)) : _after.Without(counts.Of(triage!));
                    }

                    _from = from;
                }

                return _after;
            }
        }
    }
}
