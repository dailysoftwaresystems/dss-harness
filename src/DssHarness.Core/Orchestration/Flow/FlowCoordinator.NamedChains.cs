namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What the names triages give lead to, kept: where each chain of joins or of repeats ends, and where each issue's fix
/// stands - each made once and let go where what it reads turned, every other standing as it was, so a look over the issues
/// and the door that refuses an answer ask each in a look, never walking a chain for each issue they read, nor a fix's
/// visits again for each triage beside it that turns.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>What the names triages give lead to, as last read (<see cref="Chains"/>); null before anything asked.</summary>
    private NamedChains? _namedChains;

    /// <summary>The triages that turned, each for itself or for a visit of its fix, since what the names lead to was last read (<see cref="Chains"/>).</summary>
    private readonly HashSet<FlowInstance> _chainsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What the names triages give lead to, kept for the run's state as it stands: what reads a triage that turned since it
    /// was last asked (<see cref="NamedAround"/>) is let go first, and made again as it is next asked; every other stands.
    /// </summary>
    private NamedChains Chains
    {
        get
        {
            var chains = _namedChains ??= new(this);

            if (_chainsTurned.Count > 0)
            {
                chains.LetGo(NamedAround(_chainsTurned));
                _chainsTurned.Clear();
            }

            return chains;
        }
    }

    /// <summary>
    /// The triages a name may read otherwise since the run last settled the issues named after another's
    /// (<see cref="SettleNamedIssues"/>): each that turned, for itself or for a visit of its fix (<see cref="ChainsTurned"/>).
    /// </summary>
    private readonly HashSet<FlowInstance> _settleTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The same, since the run last judged whether the issues that stop a step may yet be fixed (<see cref="UnsettledOf"/>).</summary>
    private readonly HashSet<FlowInstance> _stopsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The steps an issue that stops them was judged again of, and which are to be looked at (<see cref="TakeWhatStoppedTurned"/>).</summary>
    private readonly HashSet<FlowInstance> _stoppedTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The same, since the run last counted its issues by what became of each (<see cref="PreExistingCounts"/>).</summary>
    private readonly HashSet<FlowInstance> _countsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>The same, since the run last read which fixes the issues named after another's lead to, and what those do (<see cref="NamedFixesOf"/>).</summary>
    private readonly HashSet<FlowInstance> _leadsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>Which fixes of another's issue the triages of each issue lead to, as last read (<see cref="NamedFixesOf"/>).</summary>
    private readonly NamedFixes _namedFixes = new();

    /// <summary>The places in the tally taken or changed since the run last counted its issues (<see cref="PreExistingCounts"/>).</summary>
    private readonly HashSet<int> _countsTurnedAt = [];

    /// <summary>How each place in the tally was last counted (<see cref="PreExistingCounts"/>), by its place.</summary>
    private readonly List<IssueCounted> _countedAt = [];

    /// <summary>For each triage the tally holds an issue of: the places it holds, as they were last counted.</summary>
    private readonly Dictionary<FlowInstance, HashSet<int>> _countedPlaces = new(ReferenceEqualityComparer.Instance);

    /// <summary>The id of each issue the recovery takes, at its place in the tally, as the run last counted its issues (<see cref="IssuesTheRecoveryTakes"/>).</summary>
    private readonly FlowPlacedNames _taken = new();

    /// <summary>The run's issues counted by what became of each, as last counted: listed, fixed, duplicate, unproven.</summary>
    private (int Listed, int Fixed, int Duplicate, int Unproven) _issuesCounted;

    /// <summary>
    /// For each step issues it reported stop: those of them that keep it still (<see cref="KeepsItsStep"/>), as each was
    /// last judged - judged again only where what it reads turned (<see cref="UnsettledOf"/>).
    /// </summary>
    private readonly Dictionary<FlowInstance, FlowMadeOrder.Stored> _unsettled = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Told as anything a chain of names or a fix's standing reads turned - a triage, a visit of the recovery or the marks
    /// kept of it (<see cref="VisitMarks"/>), a fix that waits (<see cref="PendingFixes"/>), as <see cref="FixesTurned"/>,
    /// <see cref="SourceTurned"/> and the waiting fixes tell it: <paramref name="at"/>, the triage that
    /// turned or whose fix's visit did, is kept as turned for those that read names as they go on: what is kept of where the
    /// names lead and each fix stands (<see cref="Chains"/>), which lets go what reads it, so nothing kept ever answers for a
    /// state the run has left; the settling of the
    /// issues named after another's (<see cref="SettleNamedIssues"/>), the judging of the issues that stop a step
    /// (<see cref="UnsettledOf"/>), the fixes those names lead to (<see cref="NamedFixesOf"/>) and the counts of the run's
    /// issues (<see cref="PreExistingCounts"/>), each of which asks again only what can read it (<see cref="NamedAround"/>).
    /// </summary>
    /// <param name="at">The triage that turned, or the source of the visit that did; null where a visit has none.</param>
    private void ChainsTurned(FlowInstance? at)
    {
        if (at is not null)
        {
            _ = _chainsTurned.Add(at);
            _ = _settleTurned.Add(at);
            _ = _stopsTurned.Add(at);
            _ = _countsTurned.Add(at);
            _ = _leadsTurned.Add(at);
            _ = _standsTurned.Add(at);
            _ = _undecidedTurned.Add(at);
            _ = _fixedNowTurned.Add(at);
        }
    }

    /// <summary>
    /// What the fixes of other issues that the triages of <paramref name="issue"/> joined or repeat lead to
    /// (<see cref="FixSourceOf"/>) have done and do for it, kept as they turn: the visits at work on it, where each fix was
    /// first done and the visit each did last - what a fix of the issue waits for (<see cref="FixWaitsFor"/>), whether a
    /// report met it after its fix (<see cref="MetAfterItsFix"/>) and what a visit goes on from (<see cref="ThreadOf"/>) ask.
    /// Each triage is read again only where what it reads turned since the last reading (<see cref="NamedAround"/>), and then
    /// each fix one of those leads to or led to, once: so asking costs a look, never the triages of the issue nor the fixes
    /// they lead to, however many were done long ago.
    /// </summary>
    /// <param name="issue">An issue, by its title at its place.</param>
    private IssueNamedFixes NamedFixesOf((string Title, string Where) issue) => TheNamedFixes().Of(issue);

    /// <summary>Which fixes of another's issue the triages of each issue lead to, and what those do, each read again where what it reads turned (<see cref="NamedFixesOf"/>).</summary>
    private NamedFixes TheNamedFixes()
    {
        if (_leadsTurned.Count > 0)
        {
            foreach (var naming in NamedAround(_leadsTurned))
            {
                _namedFixes.Read(naming, LeadOf(naming));
            }

            _leadsTurned.Clear();

            foreach (var fix in Work.Each(_namedFixes.TakeRead()))
            {
                _namedFixes.Stand(fix, StandingThrough, _pendingFixes.Holds);
            }
        }

        return _namedFixes;
    }

    /// <summary>
    /// What the fix <paramref name="lead"/> leads to has done and does for an issue whose triage goes with the visits that
    /// lead goes with (<see cref="GoesWith"/>): of those, the one at work the run made first, and of the ones that ended
    /// done where the first ended and the one made last.
    /// </summary>
    /// <param name="lead">Where the triage of the issue leads.</param>
    private (FlowInstance? AtWork, (long FirstEnded, FlowInstance LastMade)? Done) StandingThrough(NamedLead lead)
        => (_kept.FixingFor(lead.Source).FirstOrDefault(visit => GoesWith(WithKey(visit), lead.From)), Chains.StandingOf(lead.Source).DoneAfter(lead.From));

    /// <summary>
    /// The fix of another's issue <paramref name="naming"/> leads to (<see cref="FixSourceOf"/>), and the join it goes there
    /// by; null where it is no triage that ended done naming another's issue, leads to none, or leads to a triage that holds
    /// the same issue, whose visits the run keeps by the issue itself (<see cref="FlowRunKept.FixingIssue"/>,
    /// <see cref="FlowRunKept.FixedIssue"/>).
    /// </summary>
    /// <param name="naming">A triage.</param>
    private NamedLead? LeadOf(FlowInstance naming)
        => _kept.Names(naming)
            && naming.Issue is { } issue
            && FixSourceOf(naming) is ({ } source, var joined)
            && source.Issue is { } other
            && !SameIssue(other, issue)
                ? new(issue.Key(), source, joined, LedSince(joined))
                : null;

    /// <summary>Where a triage that named another's issue leads.</summary>
    /// <param name="Issue">The issue it holds, by its title at its place.</param>
    /// <param name="Source">The triage that sent the issue whose fix it leads to to fix.</param>
    /// <param name="Joined">The join it goes there by; null where it goes with every visit of that fix.</param>
    /// <param name="From">Where that join came to lead there in the run's own order (<see cref="LedSince"/>), before every other where it goes by none: a visit any triage goes with, one of a lesser place goes with too (<see cref="GoesWith"/>).</param>
    private readonly record struct NamedLead((string Title, string Where) Issue, FlowInstance Source, FlowInstance? Joined, long From);

    /// <summary>One fix of another's issue that triages of an issue lead to, and what it has done and does for that issue.</summary>
    /// <param name="issue">The issue those triages hold, by its title at its place.</param>
    /// <param name="source">The triage that sent the issue it fixes to fix.</param>
    private sealed class NamedFix((string Title, string Where) issue, FlowInstance source)
    {
        /// <summary>The issue those triages hold, by its title at its place.</summary>
        public (string Title, string Where) Issue { get; } = issue;

        /// <summary>The triage that sent the issue it fixes to fix.</summary>
        public FlowInstance Source { get; } = source;

        /// <summary>
        /// The triages that lead there, by where the join each goes by ended: the first goes with every visit any of them goes
        /// with, for a join goes with each visit whose diagnosis began after it ended (<see cref="GoesWith"/>), and one that
        /// goes by none with every one.
        /// </summary>
        public FlowKeyedOrder<long> Leading { get; } = new();

        /// <summary>The first of those triages, as the fix was last read; null where none leads there any more.</summary>
        public FlowInstance? Through { get; set; }

        /// <summary>The visit of it at work the run made first, of those <see cref="Through"/> goes with; null for none.</summary>
        public FlowInstance? AtWork { get; set; }

        /// <summary>Where the first of those visits that ended done ended, and the one made last; null where none did.</summary>
        public (long FirstEnded, FlowInstance LastMade)? Done { get; set; }

        /// <summary>Whether its source's fix waits among the fixes that wait (<see cref="PendingFixes.Holds"/>), as it was last read; false where no triage leads there.</summary>
        public bool Waits { get; set; }
    }

    /// <summary>What the fixes of other issues that one issue's triages lead to have done and do for it (<see cref="NamedFixesOf"/>).</summary>
    private sealed class IssueNamedFixes
    {
        /// <summary>None: what is answered for an issue no triage of which leads to another's fix.</summary>
        public static IssueNamedFixes None { get; } = new();

        /// <summary>Each of those fixes, by the triage that sent the issue it fixes to fix.</summary>
        public Dictionary<FlowInstance, NamedFix> Fixes { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>The visit of each at work on the issue, in the order the run made them.</summary>
        public FlowMadeOrder.Stored AtWork { get; } = new();

        /// <summary>For each that was done for the issue, the triage of the issue that leads there (<see cref="NamedFix.Through"/>), by where its first visit done ended.</summary>
        public FlowKeyedOrder<long> FirstDone { get; } = new();

        /// <summary>For each that was done for the issue, the visit it did last, in the order the run made them.</summary>
        public FlowMadeOrder.Stored LastDone { get; } = new();

        /// <summary>How many of them wait among the fixes that wait (<see cref="NamedFix.Waits"/>): a fix of the issue waits beside them (<see cref="MendsBesideAFixThatWaits"/>).</summary>
        public int Waiting { get; set; }
    }

    /// <summary>For each issue, by its title at its place: the fixes of other issues its triages lead to.</summary>
    private sealed class NamedFixes
    {
        private readonly Dictionary<(string Title, string Where), IssueNamedFixes> _ofIssue = [];
        private readonly Dictionary<FlowInstance, NamedLead> _leads = new(ReferenceEqualityComparer.Instance);

        /// <summary>For each triage that sent an issue to fix: what its fix does for each other issue that leads there.</summary>
        private readonly Dictionary<FlowInstance, HashSet<NamedFix>> _ofSource = new(ReferenceEqualityComparer.Instance);

        /// <summary>The fixes a triage read since they were last taken (<see cref="TakeRead"/>) leads to or led to.</summary>
        private readonly HashSet<NamedFix> _read = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each triage read that leads to a fix of another's issue, with where it leads.</summary>
        public IReadOnlyDictionary<FlowInstance, NamedLead> Leads => _leads;

        /// <summary>Takes <paramref name="naming"/> as leading where <paramref name="lead"/> says, in the place of where it led before.</summary>
        /// <param name="naming">A triage.</param>
        /// <param name="lead">Where it leads; null for nowhere.</param>
        public void Read(FlowInstance naming, NamedLead? lead)
        {
            Work.Step();

            if (_leads.Remove(naming, out var before))
            {
                var led = _ofIssue[before.Issue].Fixes[before.Source];
                led.Leading.TakeOut(before.From, naming);
                _ = _read.Add(led);
            }

            if (lead is not { } now)
            {
                return;
            }

            if (!_ofIssue.TryGetValue(now.Issue, out var held))
            {
                _ofIssue[now.Issue] = held = new();
            }

            if (!held.Fixes.TryGetValue(now.Source, out var fix))
            {
                held.Fixes[now.Source] = fix = new(now.Issue, now.Source);

                if (!_ofSource.TryGetValue(now.Source, out var mended))
                {
                    _ofSource[now.Source] = mended = new(ReferenceEqualityComparer.Instance);
                }

                _ = mended.Add(fix);
            }

            fix.Leading.Put(now.From, naming);
            _leads[naming] = now;
            _ = _read.Add(fix);
        }

        /// <summary>The fixes a triage read since the last taking leads to or led to, each once: what each does is to be read again (<see cref="Stand"/>).</summary>
        public IReadOnlyList<NamedFix> TakeRead()
        {
            List<NamedFix> taken = [.. _read];
            _read.Clear();
            return taken;
        }

        /// <summary>Puts <paramref name="fix"/> where it stands now, in the place of where it stood, and lets go of it where no triage leads there any more.</summary>
        /// <param name="fix">A fix a triage was read to lead to, or to have led to.</param>
        /// <param name="standing">What the fix a triage leads to has done and does for the issue of that triage (<see cref="StandingThrough"/>).</param>
        /// <param name="waits">Whether the fix a triage sent waits among the fixes that wait (<see cref="PendingFixes.Holds"/>), whose turning tells the triages that lead there (<see cref="ChainsTurned"/>).</param>
        public void Stand(NamedFix fix, Func<NamedLead, (FlowInstance? AtWork, (long FirstEnded, FlowInstance LastMade)? Done)> standing, Func<FlowInstance, bool> waits)
        {
            var held = _ofIssue[fix.Issue];

            if (fix.Waits)
            {
                held.Waiting--;
            }

            if (fix.AtWork is { } worked)
            {
                held.AtWork.TakeOut(worked);
            }

            if (fix.Done is { } was)
            {
                held.FirstDone.TakeOut(was.FirstEnded, fix.Through!);
                held.LastDone.TakeOut(was.LastMade);
            }

            fix.Through = fix.Leading.Oldest.FirstOrDefault();
            (fix.AtWork, fix.Done) = fix.Through is { } through ? standing(_leads[through]) : (null, null);
            fix.Waits = fix.Through is not null && waits(fix.Source);

            if (fix.Waits)
            {
                held.Waiting++;
            }

            if (fix.AtWork is { } works)
            {
                held.AtWork.Put(works);
            }

            if (fix.Done is { } done)
            {
                held.FirstDone.Put(done.FirstEnded, fix.Through!);
                held.LastDone.Put(done.LastMade);
            }

            if (fix.Through is null)
            {
                _ = held.Fixes.Remove(fix.Source);

                if (_ofSource[fix.Source] is var mended && mended.Remove(fix) && mended.Count == 0)
                {
                    _ = _ofSource.Remove(fix.Source);
                }

                if (held.Fixes.Count == 0)
                {
                    _ = _ofIssue.Remove(fix.Issue);
                }
            }
        }

        /// <summary>Where the fix <paramref name="naming"/> leads to was first done for its issue (<see cref="IssueNamedFixes.FirstDone"/>), in the run's own order.</summary>
        /// <param name="naming">A triage that stands for a fix done for its issue.</param>
        public long FirstDoneOf(FlowInstance naming)
        {
            var lead = _leads[naming];
            return _ofIssue[lead.Issue].Fixes[lead.Source].Done!.Value.FirstEnded;
        }

        /// <summary>The fixes of other issues the triages of the issue <paramref name="issue"/> lead to.</summary>
        /// <param name="issue">The issue, by its title at its place.</param>
        public IssueNamedFixes Of((string Title, string Where) issue) => _ofIssue.GetValueOrDefault(issue, IssueNamedFixes.None);

        /// <summary>What the fix <paramref name="source"/> sent does for each other issue a triage of which leads to it: the issues its next visit fixes beside its own.</summary>
        /// <param name="source">A triage that sent an issue to fix.</param>
        public IReadOnlyCollection<NamedFix> OfSource(FlowInstance source) => _ofSource.TryGetValue(source, out var mended) ? mended : [];

        /// <summary>Each issue whose triages lead to a fix of another's, with those fixes.</summary>
        public IEnumerable<KeyValuePair<(string Title, string Where), IssueNamedFixes>> All => _ofIssue;
    }

    /// <summary>How one place in the tally was counted: its triage, and which of the run's counts it was in.</summary>
    /// <param name="Triage">The triage of the issue there; null for none.</param>
    /// <param name="Listed">Whether it was counted listed.</param>
    /// <param name="Fixed">Whether it was counted fixed.</param>
    /// <param name="Duplicate">Whether it was counted a duplicate.</param>
    /// <param name="Unproven">Whether it was counted unproven.</param>
    /// <param name="Taken">Its id, where the recovery takes it (<see cref="TakenByTheRecovery"/>); null where it does not.</param>
    private readonly record struct IssueCounted(FlowInstance? Triage, bool Listed, bool Fixed, bool Duplicate, bool Unproven, string? Taken);

    /// <summary>
    /// The run's issues counted by what became of each, as its records say them: listed and unproven by the tally's own
    /// state, fixed and duplicate by what the run's words make of each (<see cref="StateOf"/>) - an issue fixed with the
    /// one it joined is fixed, as that one is, and a duplicate of an issue whose triage ended without deciding is counted
    /// where its own triage again counts it; null where the tally holds none. Each place is counted again only where it was
    /// taken or changed, or its triage's words may read otherwise (<see cref="NamedAround"/> of what turned), every other as
    /// it was last counted: a record of the run costs what turned, never every issue the run took. A place owed the next
    /// round is said settled by that round's list, which counts it in neither count it may move between.
    /// </summary>
    /// <param name="reading">
    /// Null where what is counted again is kept, the ids of the issues the recovery takes kept in the run's own, which the
    /// checks are handed (<see cref="IssuesTheRecoveryTakes"/>); for a reading that changes nothing, a copy of them
    /// (<see cref="FlowPlacedNames.Copy"/>), which the ids are kept in and nothing else of the run is.
    /// </param>
    private WorkflowPreExisting? PreExistingCounts(FlowPlacedNames? reading = null)
    {
        var keep = reading is null;
        var names = reading ?? _taken;
        var again = new HashSet<int>(_countsTurnedAt);

        foreach (var triage in NamedAround(_countsTurned))
        {
            if (_countedPlaces.TryGetValue(triage, out var places))
            {
                again.UnionWith(places);
            }
        }

        var counted = _issuesCounted;

        foreach (var at in Work.Each(again))
        {
            var was = at < _countedAt.Count ? _countedAt[at] : default;
            var now = CountedOf(_tally[at]);
            counted = (
                counted.Listed + Count(now.Listed) - Count(was.Listed),
                counted.Fixed + Count(now.Fixed) - Count(was.Fixed),
                counted.Duplicate + Count(now.Duplicate) - Count(was.Duplicate),
                counted.Unproven + Count(now.Unproven) - Count(was.Unproven));
            names.Keep(at, now.Taken);

            if (!keep)
            {
                continue;
            }

            while (_countedAt.Count <= at)
            {
                _countedAt.Add(default);
            }

            _countedAt[at] = now;

            if (!ReferenceEquals(was.Triage, now.Triage))
            {
                if (was.Triage is { } before && _countedPlaces.TryGetValue(before, out var held) && held.Remove(at) && held.Count == 0)
                {
                    _ = _countedPlaces.Remove(before);
                }

                if (now.Triage is { } after)
                {
                    if (!_countedPlaces.TryGetValue(after, out var places))
                    {
                        _countedPlaces[after] = places = [];
                    }

                    _ = places.Add(at);
                }
            }
        }

        if (keep)
        {
            _issuesCounted = counted;
            _countsTurned.Clear();
            _countsTurnedAt.Clear();
        }

        return _tally.Count == 0 ? null : new WorkflowPreExisting(counted.Listed, counted.Fixed, counted.Duplicate, counted.Unproven);

        static int Count(bool counts) => counts ? 1 : 0;
    }

    /// <summary>
    /// Which of the run's counts the issue <paramref name="entry"/> is in (<see cref="PreExistingCounts"/>), and whether it is
    /// among those the recovery takes (<see cref="IssuesTheRecoveryTakes"/>), which its triage's words say too: the one rule of
    /// it. Listed and unproven by the tally's own state; fixed where the run's words say it fixed, or fixed with the issue it
    /// joined, as that one is; a duplicate where they say it one - none where its triage is owed one of its own again,
    /// which counts it (<see cref="StateOf"/>).
    /// </summary>
    /// <param name="entry">An issue of the tally.</param>
    private IssueCounted CountedOf(PreExistingTally entry)
    {
        var state = StateOf(entry);

        return new(
            entry.Triage,
            entry.State == "listed",
            state is { } said && (said == "fixed" || said.StartsWith("fixed with ", StringComparison.Ordinal)),
            state?.StartsWith("duplicate", StringComparison.Ordinal) == true,
            entry.State == "unproven",
            RecoveryTakes(entry, state) ? entry.Id : null);
    }

    /// <summary>
    /// The triages each being given one of its own again now (<see cref="SettleNamedIssues"/>), all together: as any of those raised
    /// turns, none of these is told by the name it gave (<see cref="NamedAround"/>), for its own is raised next, and tells it.
    /// </summary>
    private readonly HashSet<FlowInstance> _owedTogether = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Every triage whose reading of a name may turn as <paramref name="turned"/> did, each once: those triages themselves,
    /// every triage that ended done naming one of them (<see cref="FlowRunKept.NamersOf"/>), save a repeat triaged again on its own
    /// since, which reads nothing of it any more (<see cref="GivenUp"/>), and every earlier triage of
    /// the same issue, step and reporter that one may be the triage of its own again of (<see cref="AgainOf"/>) - and the
    /// same of each of those, and so on. Every chain of names (<see cref="NamedChains.EndFrom"/>), every walk to the
    /// triage that holds an issue now (<see cref="HolderFrom"/>) and every standing a name reads goes from a triage to
    /// the one it names or to its triage again, so what turned reaches each triage whose reading reads it, and no other:
    /// what is asked again costs what names what turned, never every triage that names another.
    /// </summary>
    /// <param name="turned">Triages that turned.</param>
    private List<FlowInstance> NamedAround(IEnumerable<FlowInstance> turned)
    {
        var seen = new HashSet<FlowInstance>(ReferenceEqualityComparer.Instance);
        var around = new Stack<FlowInstance>();

        foreach (var each in Work.Each(turned))
        {
            if (seen.Add(each))
            {
                around.Push(each);
            }
        }

        while (around.TryPop(out var at))
        {
            foreach (var namer in Work.Each(_kept.NamersOf(at.Id)))
            {
                // A repeat triaged again on its own reads nothing any more of what it named: that triage says what becomes of it.
                if (!(CourseOf(namer) == "duplicate" && (_owedTogether.Contains(namer) || GivenUp(namer))) && seen.Add(namer))
                {
                    around.Push(namer);
                }
            }

            foreach (var earlier in AgainFrom(at))
            {
                if (seen.Add(earlier))
                {
                    around.Push(earlier);
                }
            }
        }

        return [.. seen];
    }

    /// <summary>
    /// The triage <paramref name="again"/> may be the triage of its own again of (<see cref="AgainOf"/>): the one of the same
    /// issue, step and reporter made just before it - what that rule reads, read from the other end, for the rule takes the
    /// first made after; none for one that holds no issue, or the first of its report. One look, however many triages the
    /// issue had.
    /// </summary>
    /// <param name="again">A triage.</param>
    private IEnumerable<FlowInstance> AgainFrom(FlowInstance again)
        => _kept.OfReport(again).JustBefore(again) is { } named && named.Visit < again.Visit ? [named] : [];

    /// <summary>
    /// The triages among <paramref name="around"/> that ended done naming another's issue (<see cref="FlowRunKept.Names"/>),
    /// in the order they ended: where each ended in the run's own order (<see cref="FlowInstance.EndedIn"/>), then where the
    /// run made it - one a record written before the order was kept says none of ended before every one that does.
    /// </summary>
    /// <param name="around">Triages.</param>
    private List<FlowInstance> NamingAmong(IEnumerable<FlowInstance> around)
        => [.. around.Where(_kept.Names).OrderBy(named => named.EndedIn).ThenBy(named => named.MadeAt)];

    /// <summary>
    /// Those of the triages <paramref name="reporter"/> raised whose issues stop it (<see cref="FlowRunKept.Stopping"/>) that
    /// keep it still (<see cref="KeepsItsStep"/>): each judged again only where it reads what turned since the last
    /// judging (<see cref="NamedAround"/>), every other as it was last judged - so asking costs what turned and what names
    /// it, never every issue the step reported.
    /// </summary>
    /// <param name="reporter">A step issues it reported may stop.</param>
    private FlowMadeOrder UnsettledOf(FlowInstance reporter)
    {
        JudgeWhatTurned();
        return _unsettled.TryGetValue(reporter, out var left) ? left : FlowMadeOrder.None;
    }

    /// <summary>
    /// Keeps what <paramref name="step"/>, which issues it reported stop, waits for of them (<see cref="FlowInstance.WaitsForIssues"/>):
    /// the first the run raised of those whose triage or fix is still to settle it (<see cref="UnsettledOf"/>), and how many more there
    /// are, so what is said as each of many is settled costs one look; and once all are, its own rerun, from
    /// the moment a visit that fixed one owes it (<see cref="FixedSince"/>) till it is made. Nothing for one that did not end done, for one that may
    /// run again no more whatever becomes of the issue (<see cref="RunsAgainAs"/>), nor for one
    /// <list type="bullet">
    /// <item>of a visit of the recovery that is over: what it built stands as it built it, and nothing runs in it again. One at work
    /// stays open while an issue stops a step of it, and that issue is fixed beside it (<see cref="FixWaitsFor"/>); where the
    /// two wait for each other, the step that closes the circle fails (<see cref="CutTheCircles"/>);</item>
    /// <item>in a scope the plan update under way is planned in, where that is not the flow's top: the hold keeps the fix from starting till that plan stands
    /// (<see cref="HeldForThePlanning"/>), so the planning never waits for the fix - the step does again once the hold is over, save the one that made that plan, which is over with it.</item>
    /// </list>
    /// One an issue stopped stays stopped while something that turned of the issues is still to be settled (<see cref="SettlesFirst"/>),
    /// for that may have an issue of it, only listed, fixed after all: it is looked at again once it is, in the round that comes or by
    /// the session that takes the run up, and all that asks whether its work is over - what depends on it, the ending it answers, the
    /// group it is in - reads that here.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="takenUp">Whether the run, or the group the step is in, is taken up where it stood, so whether an issue stopped it till now is not known.</param>
    /// <returns>Whether that is other than it was.</returns>
    private bool WaitForItsIssues(FlowInstance step, bool takenUp = false)
    {
        var was = step.StoppedByAnIssue;
        StayWithoutWhatWasLetGo(step);
        GoOnBesideOlderFailures(step);
        var unsettled = UnsettledOf(step);
        var stays = (was || takenUp) && SettlesFirst;
        var waited = step.WaitsForIssues is not null;
        step.WaitsForIssues = IssuesWaitedFor(step, unsettled, stays);

        if (waited != step.WaitsForIssues is not null)
        {
            // What it waits for a person's answer about, or no more, though none of its issues turned.
            _answersTurned.UnionWith(Work.Each(unsettled));
        }

        if (stays && unsettled.Count == 0 && step.WaitsForIssues is not null)
        {
            _ = _stoppedTurned.Add(step);
        }

        if (step is { State: FlowInstanceState.Done, WaitsForIssues: null } && (was || _kept.Stopping(step).Count > 0) && FailingAround(step))
        {
            LetItsEndingGo(step);
        }

        // What a person decided of its issues is kept once all that turned is settled.
        _ = _goOnFor.Add(step);

        if (was && !step.StoppedByAnIssue)
        {
            _nothingStops.Enqueue(step);
        }

        return was != step.StoppedByAnIssue;
    }

    /// <summary>What <paramref name="step"/> waits for of the issues that stop it, of which <paramref name="unsettled"/> may yet be fixed, and whether it <paramref name="stays"/> stopped by any (<see cref="WaitForItsIssues"/>).</summary>
    private string? IssuesWaitedFor(FlowInstance step, FlowMadeOrder unsettled, bool stays = false)
    {
        if (step.State != FlowInstanceState.Done || RecoveryAround(step) is { Left: false } || (InHeldScope(step.DeclaredScope) && !InHeldScope(_top)) || RunsAgainAs(step) is null)
        {
            return null;
        }

        var waited = unsettled.Count > 0 ? unsettled : _redirects.SendsBack(step) || FixedSince(step) is not null ? _kept.Stopping(step) : FlowMadeOrder.None;

        if (waited.Oldest is { } first)
        {
            return FlowWaits.Issue(TitleOf(first), first.Spelling, waited.Count - 1, FixedByWhom(first));
        }

        return IsToRunAgain(step) ? FlowWaits.NextAttempt
            : stays && _kept.Stopping(step) is { Oldest: { } was } stopping ? FlowWaits.Settling(TitleOf(was), was.Spelling, stopping.Count - 1)
            : null;
    }

    /// <summary>Keeps it of every step that may wait for an issue (<see cref="WaitForItsIssues"/>): as a session begins, and as the hold of a plan update turns.</summary>
    /// <param name="takenUp">Whether a session begins.</param>
    private void WaitForTheIssuesAnew(bool takenUp = false)
    {
        JudgeWhatTurned();
        var asked = Work.Each(_unsettled.Keys.Concat(_stoppedTurned).Concat(_redirects.Select(redirect => redirect.SentBack).OfType<FlowInstance>())).Distinct().OrderBy(step => step.MadeAt).ToList();

        if (takenUp)
        {
            // Those the process ended before owing again: a group in progress holds none else whose ending is left.
            _endingsLeft.UnionWith(asked.Where(step => _kept.Stopping(step).Count > 0 && IsEndingLeft(step) && !FailingAround(step) && step.DeclaredScope is { } scope && ScopeDraws(scope)));
        }

        foreach (var step in asked)
        {
            _ = WaitForItsIssues(step, takenUp);
        }

        OweTheEndingsLeft();
    }

    /// <summary>The steps an issue stopped whose failed group a plan update put in progress again, till what that failure let go of their endings is owed again (<see cref="OweTheEndingsLeft"/>).</summary>
    private readonly HashSet<FlowInstance> _endingsLeft = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Has each step an issue stopped, whose failed group is in progress again, owe its ending again (<see cref="OweItsEndingAgain"/>) and stand stopped as before
    /// (<see cref="WaitAgainForTheirIssues"/>). Not while the hold of an update planned there covers it: nothing there waits for an issue then, so its ending would be
    /// followed on work half made; it is as the hold lifts, or as a session begins.
    /// </summary>
    private void OweTheEndingsLeft()
    {
        if (_endingsLeft.Count == 0)
        {
            return;
        }

        var due = Work.Each(_endingsLeft).Where(step => !InHeldScope(step.DeclaredScope) || InHeldScope(_top)).OrderBy(step => step.MadeAt).ToList();
        _endingsLeft.ExceptWith(due);

        // One run again meanwhile left its ending behind it.
        _ = due.RemoveAll(step => step.LeftBy is not null);

        foreach (var step in due)
        {
            OweItsEndingAgain(step);
        }

        WaitAgainForTheirIssues(due);
    }

    /// <summary>The steps an issue of which was judged again since this was last asked (<see cref="JudgeWhatTurned"/>), each once, in the order the run made them: what <see cref="RunTheReportersAgain"/> looks at.</summary>
    private List<FlowInstance> TakeWhatStoppedTurned()
    {
        JudgeWhatTurned();

        if (_stoppedTurned.Count == 0)
        {
            return [];
        }

        var turned = Work.Each(_stoppedTurned).OrderBy(reporter => reporter.MadeAt).ToList();
        _stoppedTurned.Clear();
        return turned;
    }

    /// <summary>Judges again whether each issue that stops a step keeps it still (<see cref="KeepsItsStep"/>) where what that reads turned (<see cref="UnsettledOf"/>), and keeps that its step is to be looked at.</summary>
    private void JudgeWhatTurned()
    {
        if (_stopsTurned.Count == 0)
        {
            return;
        }

        var turned = NamedAround(_stopsTurned);
        _stopsTurned.Clear();

        foreach (var triage in turned)
        {
            if (triage.RaisedBy is not { } raiser)
            {
                continue;
            }

            var stops = _kept.Stopping(raiser).Holds(triage);

            // One that stopped its step till now, and does no more for a person had decided on it, turns its step too: that one goes on.
            if (stops || (_unsettled.TryGetValue(raiser, out var before) && before.Holds(triage)))
            {
                _ = _stoppedTurned.Add(raiser);
            }

            if (stops && KeepsItsStep(triage))
            {
                if (!_unsettled.TryGetValue(raiser, out var unsettled))
                {
                    _unsettled[raiser] = unsettled = new();
                }

                unsettled.Put(triage);
            }
            else if (_unsettled.TryGetValue(raiser, out var held))
            {
                held.TakeOut(triage);

                if (held.Count == 0)
                {
                    _ = _unsettled.Remove(raiser);
                }
            }

            CountWhoWaits(triage);
            _ = _answersTurned.Add(triage);
        }
    }

    /// <summary>For each triage of an issue met beside a visit's way whose fix a stopped step of a visit waits for, those of that step's own triages that say so (<see cref="AVisitWaitsForTheFixOf"/>).</summary>
    private readonly Dictionary<FlowInstance, HashSet<FlowInstance>> _waitedForInAVisit = new(ReferenceEqualityComparer.Instance);

    /// <summary>The same, by the stopped step's triage: which fix it waits for.</summary>
    private readonly Dictionary<FlowInstance, FlowInstance> _waitsInAVisit = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Keeps which fix <paramref name="triage"/>, of an issue that stops a step of a visit of the recovery, waits for where that is
    /// another triage's - its issue is the same, or has its cause - and, where that fix waits for the visit its own reporter is of,
    /// has it asked again by itself: held back for that visit, it would be waited for by a visit at work. Told where that turns alone
    /// (<see cref="CountWhoWaits"/>), so the two never differ.
    /// </summary>
    /// <param name="triage">A triage whose fix, or whose step's wait for it, turned.</param>
    private void KeepWhichFixAVisitWaitsFor(FlowInstance triage)
    {
        if (_waitsInAVisit.Remove(triage, out var before) && _waitedForInAVisit[before] is var kept && kept.Remove(triage) && kept.Count == 0)
        {
            _ = _waitedForInAVisit.Remove(before);
        }

        // Which fix its reporter waits for is kept already, for the seats (CountWhoWaits).
        if (RecoveryAround(triage.RaisedBy!) is null || _waitedFor.GetValueOrDefault(triage) is not { Issue.Blocks: false } source || ReferenceEquals(source, triage))
        {
            return;
        }

        _waitsInAVisit[triage] = source;
        _ = (_waitedForInAVisit.TryGetValue(source, out var with) ? with : _waitedForInAVisit[source] = new(ReferenceEqualityComparer.Instance)).Add(triage);

        if (AVisitWaitsForTheFixOf(source))
        {
            _pendingFixes.AskByItself(source);
        }
    }

    /// <summary>
    /// Whether a step an issue stopped, in a visit of the recovery at work, waits for the fix <paramref name="source"/> sent: such a
    /// fix is made beside the visit whose step met it beside its way, never held for that visit's end (<see cref="FixWaitsFor"/>).
    /// </summary>
    /// <param name="source">A triage.</param>
    private bool AVisitWaitsForTheFixOf(FlowInstance source)
        => _waitedForInAVisit.TryGetValue(source, out var waiting)
            && Work.Each(waiting).Any(triage => triage.RaisedBy is { StoppedByAnIssue: true } step
                && RecoveryAround(step) is { } visit && FixAtWork(visit)
                && _unsettled.TryGetValue(step, out var unsettled) && unsettled.Holds(triage));

    /// <summary>
    /// Where the issue a triage holds stands, as a join to it, a name of it and a look at it read it: where it stands
    /// (<see cref="FateOf"/>), where in the run's own order it ended without a fix (<see cref="NotFixedIn"/>), the
    /// visits of the recovery it raised that ended done, in the order the run made them - which a report asks whether it
    /// met after (<see cref="TakenIssues.FixesMet"/>) - and what a join reads of the visits (<see cref="IsWith"/>): the key of the done
    /// visit every join that goes with any goes with, and of the visit at work any join that is not with one is not with -
    /// so a join is read in a look, never by its visits. Made by <see cref="Of"/> alone, in one pass over the visits.
    /// </summary>
    private sealed class IssueStanding
    {
        /// <summary>
        /// The done visits by the key a join is read against, the least first, each with where the first of it and those after
        /// it ended and the one of them made last (<see cref="DoneAfter"/>).
        /// </summary>
        private readonly (long Key, long FirstEnded, FlowInstance LastMade)[] _doneFrom;

        /// <summary>Makes it of what <see cref="Of"/> read in its pass, and of nothing else.</summary>
        private IssueStanding(IssueFate fate, long notFixedIn, IReadOnlyList<FlowInstance> done, (long Key, long FirstEnded, FlowInstance LastMade)[] doneFrom, long atWorkEarliest)
            => (Fate, NotFixedIn, Done, _doneFrom, AtWorkEarliest) = (fate, notFixedIn, done, doneFrom, atWorkEarliest);

        /// <summary>Where it stands.</summary>
        public IssueFate Fate { get; }

        /// <summary>
        /// Where in the run's own order it ended without a fix (<see cref="IssueFate.NotFixed"/>): its triage's end, or the
        /// end of the last visit of its fix, whichever came later, 1 at the least; 0 where it has not.
        /// </summary>
        public long NotFixedIn { get; }

        /// <summary>The visits of its fix that ended done, in the order the run made them.</summary>
        public IReadOnlyList<FlowInstance> Done { get; }

        /// <summary>The greatest key a join is read against (<see cref="WithKey"/>) of <see cref="Done"/>; 0 where it holds none.</summary>
        public long DoneLatest => _doneFrom is [.., var latest] ? latest.Key : 0;

        /// <summary>
        /// Of the done visits a join that ended at <paramref name="from"/> goes with (<see cref="GoesWith"/>) - those
        /// whose key is the greater: where the first of them ended, and the one made last; null where there is none. One look,
        /// down the visits by their keys, however many were done before.
        /// </summary>
        /// <param name="from">Where the join ended in the run's own order; before every visit where none is gone by.</param>
        public (long FirstEnded, FlowInstance LastMade)? DoneAfter(long from)
        {
            Work.Step();
            var low = FirstGoingWith(_doneFrom.Length, at => _doneFrom[at].Key, from);

            return low < _doneFrom.Length ? (_doneFrom[low].FirstEnded, _doneFrom[low].LastMade) : null;
        }

        /// <summary>
        /// Of <paramref name="count"/> done visits kept by the key a join is read against (<see cref="WithKey"/>), the least
        /// first, where the first a join that ended at <paramref name="from"/> goes with stands (<see cref="GoesWith"/>), each
        /// after it going with it too; <paramref name="count"/> where none does. One search down the keys: the one owner of
        /// which of a fix's done visits a join goes with (<see cref="DoneAfter"/>).
        /// </summary>
        /// <param name="count">How many visits.</param>
        /// <param name="keyAt">The key of the visit at a place among them.</param>
        /// <param name="from">Where the join ended in the run's own order; before every visit where none is gone by.</param>
        public static int FirstGoingWith(int count, Func<int, long> keyAt, long from)
        {
            var (low, high) = (0, count);

            while (low < high)
            {
                var middle = low + ((high - low) / 2);
                (low, high) = GoesWith(keyAt(middle), from) ? (low, middle) : (middle + 1, high);
            }

            return low;
        }

        /// <summary>
        /// What two stretches of a fix's done visits give a join that goes with both: where the first of them ended, and the
        /// one of them the run made last - a stretch that holds none (its last made null) giving nothing. The one owner of the
        /// rule, which the run's standing folds its visits by (<see cref="Of"/>).
        /// </summary>
        /// <param name="one">One stretch: where its first ended, and its visit made last; null for none.</param>
        /// <param name="other">The other.</param>
        public static (long FirstEnded, FlowInstance? LastMade) Given((long FirstEnded, FlowInstance? LastMade) one, (long FirstEnded, FlowInstance? LastMade) other)
            => (
                one.LastMade is null ? other.FirstEnded : other.LastMade is null ? one.FirstEnded : Math.Min(one.FirstEnded, other.FirstEnded),
                one.LastMade is null || (other.LastMade is not null && other.LastMade.MadeAt > one.LastMade.MadeAt) ? other.LastMade : one.LastMade);

        /// <summary>The least key a join is read against (<see cref="WithKey"/>) of the visits of its fix at work (<see cref="FixAtWork"/>); <see cref="long.MaxValue"/> where it holds none.</summary>
        public long AtWorkEarliest { get; }

        /// <summary>
        /// Where an issue stands whose fix's visits are <paramref name="visits"/>, in the order the run made them: where it
        /// ended without a fix, its done visits and the two keys a join reads, each visit's key asked of
        /// <paramref name="withKey"/>, in one pass.
        /// </summary>
        /// <param name="fate">Where it stands.</param>
        /// <param name="triageEndedIn">Where its triage ended in the run's own order; 0 where it has not.</param>
        /// <param name="visits">The visits of its fix.</param>
        /// <param name="withKey">What a join is read against of a visit (<see cref="WithKey"/>).</param>
        public static IssueStanding Of(IssueFate fate, long triageEndedIn, IReadOnlyList<FlowInstance> visits, Func<FlowInstance, long> withKey)
        {
            List<FlowInstance> done = [];
            List<(long Key, long FirstEnded, FlowInstance LastMade)> from = [];
            var (atWorkEarliest, lastEnded) = (long.MaxValue, Math.Max(triageEndedIn, 1));

            foreach (var visit in Work.Each(visits))
            {
                lastEnded = Math.Max(lastEnded, visit.EndedIn);

                if (visit.State == FlowInstanceState.Done)
                {
                    done.Add(visit);
                    from.Add((withKey(visit), visit.EndedIn, visit));
                }

                if (FixAtWork(visit))
                {
                    atWorkEarliest = Math.Min(atWorkEarliest, withKey(visit));
                }
            }

            // By the key, and then each takes in what those after it say, from the last back.
            (long Key, long FirstEnded, FlowInstance LastMade)[] doneFrom = [.. from.OrderBy(visit => visit.Key)];

            for (var at = doneFrom.Length - 2; at >= 0; at--)
            {
                var (each, after) = (doneFrom[at], doneFrom[at + 1]);
                var (firstEnded, lastMade) = Given((each.FirstEnded, each.LastMade), (after.FirstEnded, after.LastMade));
                doneFrom[at] = (each.Key, firstEnded, lastMade!);
            }

            return new(fate, fate == IssueFate.NotFixed ? lastEnded : 0, done, doneFrom, atWorkEarliest);
        }
    }

    /// <summary>
    /// The one keeper of what the names triages give lead to (<see cref="EndFrom"/>) and of where each issue's fix stands
    /// (<see cref="StandingOf"/>), for the run's state as it stands: each made as it is first asked and kept until anything
    /// it read turns (<see cref="ChainsTurned"/>), when it is let go (<see cref="LetGo"/>) and no other is - so a triage that
    /// turns beside a fix never has that fix's visits read again. A chain is walked once for every triage on it -
    /// each it passes kept with the end it leads to - so a look over k issues joined one to the next costs k steps, never
    /// k times the chain. While an issue's part of the holds is being made
    /// (<see cref="FlowReadsKept{TAnswer}.Making"/>) that part says each thing it reads as it reads it: the chain from a triage as
    /// one thing (<see cref="ChainOf"/>), and is answered by what is kept of a standing only where that reads one triage, which is said then
    /// (<see cref="ReadsItAlone"/>) - so k issues joined to one fix never have that fix's visits read once each.
    /// </summary>
    /// <param name="run">The run whose triages it reads.</param>
    private sealed class NamedChains(FlowCoordinator run)
    {
        /// <summary>The chain of names from <paramref name="From"/>, as what an issue's part of the holds reads: told turned as anything of it does (<see cref="LetGo"/>).</summary>
        /// <param name="From">The triage it starts at.</param>
        private sealed record ChainOf(FlowInstance From);

        /// <summary>Where the chain of joins from each triage walked ends - null for one that leads to none, or round - and where the last triage it passes ended (<see cref="LedFrom"/>).</summary>
        private readonly Dictionary<FlowInstance, (FlowInstance? End, long LedIn)> _joined = new(ReferenceEqualityComparer.Instance);

        /// <summary>The same of the chain of repeats from each triage walked.</summary>
        private readonly Dictionary<FlowInstance, (FlowInstance? End, long LedIn)> _repeated = new(ReferenceEqualityComparer.Instance);

        /// <summary>Where the issue each triage asked of holds stands.</summary>
        private readonly Dictionary<FlowInstance, IssueStanding> _standing = new(ReferenceEqualityComparer.Instance);

        /// <summary>Each chain end it keeps: the triage walked, whether the chain is of joins, where it ends and where the last triage it passes ended.</summary>
        public IEnumerable<(FlowInstance Triage, bool Joining, FlowInstance? End, long LedIn)> Ends
            => _joined.Select(kept => (kept.Key, true, kept.Value.End, kept.Value.LedIn)).Concat(_repeated.Select(kept => (kept.Key, false, kept.Value.End, kept.Value.LedIn)));

        /// <summary>Each standing it keeps, by the triage whose issue it is of.</summary>
        public IEnumerable<KeyValuePair<FlowInstance, IssueStanding>> Standings => _standing;

        /// <summary>
        /// Lets go what is kept of each of <paramref name="triages"/>: where the chains of names from it end, and where its
        /// issue's fix stands - the only answers that read it, where they are all that a turn reaches
        /// (<see cref="NamedAround"/>), for a chain reads the triages it passes and its end, and a fix's standing its triage,
        /// its visits and, for a join's or a duplicate's, the one it leads to.
        /// </summary>
        /// <param name="triages">The triages that turned, and every one a chain of names leads from to one of them.</param>
        public void LetGo(IReadOnlyList<FlowInstance> triages)
        {
            foreach (var triage in Work.Each(triages))
            {
                _ = _joined.Remove(triage);
                _ = _repeated.Remove(triage);
                _ = _standing.Remove(triage);
                run._fixPartsKept?.Turned(new ChainOf(triage));
            }
        }

        /// <summary>
        /// Whether what it finds is kept, whatever it read: never while an issue's part of the holds is being made, nor while the whole reader
        /// of the holds reads each visit's marks afresh (<see cref="MarksAfresh"/>) - what a join reads of a fix's visits is
        /// of their marks, so the reader from nothing is never answered by what the kept marks made.
        /// </summary>
        private bool Keeps => run._fixPartsKept is not { Making: true } && !run._marksAfresh;

        /// <summary>
        /// The triage a chain from <paramref name="at"/> ends at: <paramref name="at"/> itself where it does not pass the name
        /// on, else where the triage it names leads, and so on (<see cref="PassesOn"/>); null where it leads to none of the
        /// run's triages, or round. Each triage it walks is kept with that end, so no chain is walked twice.
        /// </summary>
        /// <param name="at">The triage the chain starts at.</param>
        /// <param name="joining">Whether the chain is of joins, rather than of repeats.</param>
        public FlowInstance? EndFrom(FlowInstance at, bool joining) => Walked(at, joining).End;

        /// <summary>
        /// Where in the run's own order the last to end ended of the triages the chain of joins from <paramref name="at"/> passes
        /// (<see cref="PassesOn"/>): from there on a name of <paramref name="at"/> leads to the issue the chain ends at, and before it
        /// to one that was being triaged still. 0 where it passes none. Kept with that end, so it costs a look as it does.
        /// </summary>
        /// <param name="at">The triage the chain starts at.</param>
        public long LedFrom(FlowInstance at) => Walked(at, joining: true).LedIn;

        /// <summary>The chain from <paramref name="at"/>, walked once: where it ends (<see cref="EndFrom"/>), and where the last triage it passes ended (<see cref="LedFrom"/>).</summary>
        /// <param name="at">The triage the chain starts at.</param>
        /// <param name="joining">Whether the chain is of joins, rather than of repeats.</param>
        private (FlowInstance? End, long LedIn) Walked(FlowInstance at, bool joining)
        {
            var ends = joining ? _joined : _repeated;
            var keeps = Keeps;

            if (!keeps && !run._marksAfresh)
            {
                // An issue's part of the holds is being made: said as the one thing it reads, which is told turned as anything of the
                // chain does (LetGo), so k issues that each name the one before are not each a walk of the chain.
                run._fixPartsKept?.Read(new ChainOf(at));
                keeps = true;
            }

            List<FlowInstance> walked = [];
            var seen = new HashSet<FlowInstance>(ReferenceEqualityComparer.Instance);
            FlowInstance? end = null;
            var led = 0L;

            for (FlowInstance? step = at; step is not null; step = run.NamedBy(step, joining))
            {
                Work.Step();

                if (keeps && ends.TryGetValue(step, out var kept))
                {
                    (end, led) = kept;
                    break;
                }

                if (!seen.Add(step))
                {
                    // Round: none of the chain ends, so nothing asks where it led.
                    end = null;
                    break;
                }

                walked.Add(step);

                if (!run.PassesOn(step, joining))
                {
                    end = step;
                    break;
                }
            }

            // From the end back: each triage that passes the name on leads there once it ended, and those after it did.
            foreach (var each in Work.Each(Enumerable.Reverse(walked)))
            {
                led = ReferenceEquals(each, end) ? 0 : Math.Max(led, each.EndedIn);

                if (keeps)
                {
                    ends[each] = (end, led);
                }
            }

            return (end, led);
        }

        /// <summary>
        /// Whether where the issue <paramref name="triage"/> holds stands reads that triage alone - its own state and the
        /// visits of its fix, which it is told turned by - as every one does but one that passes its name on along a chain of
        /// joins (<see cref="PassesOn"/>, the one rule of it), which reads the issue it leads to (<see cref="JoiningOf"/>).
        /// </summary>
        /// <param name="triage">A triage.</param>
        private bool ReadsItAlone(FlowInstance triage) => !run.PassesOn(triage, joining: true);

        /// <summary>Where the issue <paramref name="triage"/> holds stands (<see cref="IssueStanding"/>), made once for the run's state as it stands.</summary>
        /// <param name="triage">A triage.</param>
        public IssueStanding StandingOf(FlowInstance triage)
        {
            Work.Step();
            var keeps = Keeps;

            if (!keeps && !run._marksAfresh && ReadsItAlone(triage))
            {
                // An issue's part of the holds is being made: said here, so a standing kept before it was begun is read as one made now is.
                run._fixPartsKept?.Read(triage);
                keeps = true;
            }

            if (keeps && _standing.TryGetValue(triage, out var kept))
            {
                return kept;
            }

            var visits = run.RecoveriesOf(triage).ToList();
            var fate = run.FateMade(triage, visits);
            var standing = IssueStanding.Of(fate, triage.EndedIn, visits, run.WithKey);

            if (keeps)
            {
                _standing[triage] = standing;
            }

            return standing;
        }
    }
}
