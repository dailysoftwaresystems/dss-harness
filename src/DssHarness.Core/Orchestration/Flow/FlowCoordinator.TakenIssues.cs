namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What a triage may name of the issues the run took before its own: the one reader of it, which the door's refusal of a
/// triage's answer and what a triage looks up both read.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The run's one reader of the issues taken before a triage's own (<see cref="TakenIssues"/>).</summary>
    private TakenIssues? _takenIssues;

    /// <summary>The run's one reader of the issues taken before a triage's own, made the first time it is asked.</summary>
    private TakenIssues IssuesTaken => _takenIssues ??= new(this);

    /// <summary>
    /// The one owner of which issues taken before a triage's own it may name, and of what each became before it began: the
    /// order the triages were taken in (<see cref="TakenBefore"/>, <see cref="WasTakenBefore"/>), an issue named that had
    /// ended without what the name needs (<see cref="NamedEndedBefore"/>), a fix that did not hold for a report
    /// (<see cref="FixDidNotHold"/>, read of the one walk of a fix's done visits for a report, <see cref="FixesMet"/>, which
    /// it alone makes), and what an id a triage names is refused for (<see cref="Naming"/>, which
    /// <see cref="MayJoin"/> asks) - read by the door that refuses an answer naming one it may not
    /// (<see cref="FlowCoordinator.NamedIssueRefusal"/>), by what a triage looks up (<see cref="Lines"/>), and by which triage holds an issue
    /// (<see cref="FlowCoordinator.HolderOf"/>), so none of them reads a rule of its own.
    /// </summary>
    /// <param name="run">The run whose issues it reads.</param>
    private sealed class TakenIssues(FlowCoordinator run)
    {
        /// <summary>What a triage's answer naming an issue by an id is refused for (<see cref="Naming"/>).</summary>
        public enum Named
        {
            /// <summary>Nothing: it may name the issue.</summary>
            May,

            /// <summary>A join to an id that names no triage of the run's: only an issue a triage holds is joined.</summary>
            NoTriage,

            /// <summary>A duplicate names an id nothing of the run's is told by.</summary>
            Nowhere,

            /// <summary>The issue the id names was not taken before its own (<see cref="WasTakenBefore"/>).</summary>
            TakenAfter,

            /// <summary>The issue had ended without what the name needs of it before its attempt began (<see cref="NamedEndedBefore"/>).</summary>
            EndedBefore,

            /// <summary>As its duplicate, an issue whose fix did not hold for its report (<see cref="FixDidNotHold"/>).</summary>
            FixDidNotHold,
        }

        /// <summary>
        /// What <paramref name="asking"/>, a triage, is refused for where its answer names <paramref name="id"/> as the issue
        /// its own repeats or, for <paramref name="joining"/>, the one whose root cause it shares: the one rule of it, which the
        /// door's refusal says (<see cref="FlowCoordinator.NamedIssueRefusal"/>) and what a triage looks up marks by
        /// (<see cref="MayJoin"/>, <see cref="Lines"/>), each for the id itself - so a line is marked as one it may join
        /// only where its answer naming that line's id is taken. A join names a triage instance of the run's, one taken
        /// before its own and whose issue had not ended without a fix as it began; a duplicate names one taken before its
        /// own - the tally's id of an issue listed or owed the next round where its triage was, or its records name none -
        /// or a triage's, which had not ended without deciding as it began - and, by either id, one whose fix held for its report.
        /// </summary>
        /// <param name="asking">The triage whose answer names the id.</param>
        /// <param name="id">The id its answer names.</param>
        /// <param name="joining">Whether it joins the issue, rather than repeats it.</param>
        public Named Naming(FlowInstance asking, string id, bool joining)
        {
            var named = run.HeldBySpelling(id) is { } triage && IsTriage(triage) ? triage : null;

            if (named is null && joining)
            {
                return Named.NoTriage;
            }

            // By whichever of its ids it is named: its triage's, or the one the run's list or its next round gave it.
            var took = named ?? run.StandsUnder(id);

            if (took is null)
            {
                return run._tally.Of(id) is null ? Named.Nowhere : Named.May;
            }

            if (!WasTakenBefore(asking, took))
            {
                return Named.TakenAfter;
            }

            if (named is not null && NamedEndedBefore(asking, named, joining))
            {
                return Named.EndedBefore;
            }

            if (joining)
            {
                return Named.May;
            }

            // The triage that holds the issue now: one that was given up, and triaged again as the asking one, is itself.
            if (run.HolderNow(took) is not { } holder || ReferenceEquals(holder, asking) || run.UndecidedIn(holder) > 0)
            {
                return Named.EndedBefore;
            }

            return asking.RaisedBy is { } reporter && FixDidNotHold(holder, reporter, asking.ReportedIn)
                ? Named.FixDidNotHold
                : Named.May;
        }

        /// <summary>
        /// Whether <paramref name="asking"/>, a triage, may join the issue <paramref name="id"/> names (<see cref="Naming"/>):
        /// what a look marks '[may join]' (<see cref="Lines"/>), asked of the id the line shows.
        /// </summary>
        public bool MayJoin(FlowInstance asking, string id)
            => Naming(asking, id, joining: true) == Named.May;

        /// <summary>
        /// The triage instances whose issues <paramref name="asking"/>, a triage, may name - as the issue its own repeats or
        /// the one whose root cause it shares: each taken before its own, in the order they were taken. The one owner of
        /// which issues a triage names: what it looks up (<see cref="Lines"/>) and what its
        /// answer is refused for naming (<see cref="FlowCoordinator.NamedIssueRefusal"/>) are both read from it, so no triage is offered an id
        /// its answer would be refused for. Every issue taken after its own is triaged after it and names it where it repeats
        /// it, so a pair raised together resolves to the earlier: never two that name each other, both lost.
        /// </summary>
        public IEnumerable<FlowInstance> TakenBefore(FlowInstance asking)
            => run._kept.Triages.MadeBefore(asking);

        /// <summary>
        /// Whether <paramref name="took"/> is among the triages taken before <paramref name="asking"/>'s own
        /// (<see cref="TakenBefore"/>), read from the same kept order in one look - so a refusal asks it of the one
        /// issue an answer names, never by going over every issue taken before.
        /// </summary>
        public bool WasTakenBefore(FlowInstance asking, FlowInstance took)
            => run._kept.Triages.HoldsBefore(took, asking);

        /// <summary>
        /// Whether the issue <paramref name="named"/>, which <paramref name="asking"/> - a triage - would name, had ended
        /// without what the name needs of it before <paramref name="asking"/>'s attempt began (<see cref="FlowCoordinator.NamedEnd"/>): the
        /// one rule of which issues a triage may no longer name, which its refusal (<see cref="FlowCoordinator.NamedIssueRefusal"/>) and what
        /// it looks up marked as one it may join (<see cref="Lines"/>) both read - so an issue triaged again on its own never names the
        /// one it named before again. One being triaged, being fixed or fixed already may be joined, and one being triaged or
        /// decided may be repeated.
        /// </summary>
        public bool NamedEndedBefore(FlowInstance asking, FlowInstance named, bool joining)
            => run.NamedEnd(asking, named, joining).EndedIn is > 0 and var ended && ended < asking.AttemptBegan;

        /// <summary>
        /// Whether the fix of the issue <paramref name="holder"/>, a triage, holds - its own, the one it joined and went with,
        /// or, for a duplicate, the one of the issue it repeats (<see cref="FlowCoordinator.FixesOf"/>) - did not hold for a report of it by
        /// <paramref name="reporter"/>: a visit of it ended done before the reporter's attempt that met the issue began
        /// (<see cref="FlowCoordinator.MetAfter"/>), as the one owner of a fix that did not hold reads it (<see cref="FixesMet"/>, whose
        /// one walk of a fix's done visits every reading of it asks - this the reading of one triage's): such a report
        /// is held by no triage of it (<see cref="FlowCoordinator.HolderOf"/>), the triage raised for it anew looks that issue up marked as
        /// one whose fix did not hold for its own (<see cref="Lines"/>), and its answer may not name that issue as its duplicate
        /// (<see cref="FlowCoordinator.NamedIssueRefusal"/>) - for a duplicate is settled by that fix, which was done already, and the fix
        /// that did not hold would be filed as a repeat of the fixed issue: its course is fix, and the recovery fixes it again.
        /// A workaround is no fix (<see cref="FlowCoordinator.WorkedAround"/>): a repeat of its issue follows what the person decided,
        /// or, where it stops a step or is critical, has that issue's solution built (<see cref="FlowCoordinator.ToFixFor"/>).
        /// </summary>
        /// <param name="holder">The triage whose issue's fix it asks of.</param>
        /// <param name="reporter">The step that reported the issue.</param>
        /// <param name="began">Where the attempt that reported it began in the run's own order (<see cref="FlowCoordinator.MetAfter"/>).</param>
        public bool FixDidNotHold(FlowInstance holder, FlowInstance reporter, long began)
            => !run.WorkedAround(holder) && new FixesMet(run, reporter, began).Of(holder);

        /// <summary>
        /// Whether a look of <paramref name="asking"/>'s may find an issue (<see cref="Lines"/>): the tally holds one, or a
        /// triage was taken - for a triage, before its own. What a step that looks issues up is sent to look by, at the end
        /// of its prompt (<see cref="FlowPreExistingReport.Known"/>), asked in a look or two and never by going over the
        /// issues, so no prompt costs work that grows with them; a look may still find none - a duplicate's line is left
        /// out under its issue's, a triage that holds nothing gives none, and one taken after the asking one's is not given.
        /// </summary>
        /// <param name="asking">The triage that would look; null for a step that reports issues.</param>
        public bool MayFind(FlowInstance? asking)
            => run._tally.Count > 0 || (run._kept.Triages.Oldest is { } oldest && (asking is null || oldest.MadeAt < asking.MadeAt));

        /// <summary>
        /// The issues that were there before the run which the run holds, as <c>search_issues</c> gives them: the tally's, as
        /// <c>{run.preExisting}</c> words each (<see cref="FlowCoordinator.Said"/>), a duplicate left out for its issue is
        /// there under its own, then each a triage holds that has not ended, being triaged, with its triage's id. A triage
        /// is given only those taken before its own (<see cref="WasTakenBefore"/>, <see cref="TakenBefore"/>) - one the
        /// run listed or owes the next round whose records name no triage among them - each line ending '[may join]' where
        /// its answer may join the issue by the line's own id (<see cref="MayJoin"/>, never a listed issue's or one owed the
        /// next round, which no triage holds) and a triage's '[fixed before yours was met]' where its fix did not hold for
        /// the asking triage's report (<see cref="FixDidNotHold"/>), or '[worked around before yours was met]' where what was done
        /// is a workaround: read from the rules its answer is refused by, so it is
        /// never offered an id its answer would be refused for. Only those whose line as it is given - its marks among it -
        /// holds <paramref name="text"/>, case folded, where it is given. Each look goes over the tally and the triages taken
        /// before the asking one once, as the run keeps them, and over nothing else: what a line says and its marks are read
        /// of where each name leads and where each fix stands, kept (<see cref="FlowCoordinator.NamedChains"/>), a look each,
        /// and each fix's visits that ended done asked once for the look's one report (<see cref="FixesMet"/>)
        /// - never a chain of joins or repeats, nor the visits of a fix, walked for a line.
        /// </summary>
        /// <param name="asking">The triage that looks; null for a step that reports issues, which is given every one.</param>
        /// <param name="text">What a line given holds; null for every line.</param>
        public List<string> Lines(FlowInstance? asking, string? text)
        {
            List<string> found = [];

            // What each fix's done visits gave for the asking triage's report, kept for this look alone: every line asks it of
            // the one report.
            var met = asking?.RaisedBy is { } reporter ? new FixesMet(run, reporter, asking.ReportedIn) : null;

            foreach (var entry in Core.Work.Each(run._tally))
            {
                if (!entry.State.StartsWith("duplicate", StringComparison.Ordinal)
                    && (asking is null || entry.Triage is not { } took || WasTakenBefore(asking, took))
                    && run.Said(entry) is { } line)
                {
                    Add(line, entry.Id, entry.Triage);
                }
            }

            foreach (var triage in asking is null ? run._kept.Triages : TakenBefore(asking))
            {
                if (run.HoldsIssue(triage) && triage.State != FlowInstanceState.Done)
                {
                    Add($"{triage.Spelling}: {(triage.WaitingQuestion is not null && CourseOf(triage) == AskCourse ? "asked of a person" : "being triaged")} - {triage.Issue!.Title} ({triage.Issue.Where})", triage.Spelling, triage);
                }
            }

            return found;

            // A line as the agent reads it, its marks among it, which the call's text is matched against.
            void Add(string line, string id, FlowInstance? triage)
            {
                if (asking is not null)
                {
                    var joinable = MayJoin(asking, id) ? " [may join]" : string.Empty;
                    var fixedBefore = triage is not null && met is not null && met.Of(triage)
                        ? run.WorkedAround(triage) ? " [worked around before yours was met]" : " [fixed before yours was met]"
                        : string.Empty;
                    line += joinable + fixedBefore;
                }

                if (text is null || line.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(line);
                }
            }
        }

        /// <summary>
        /// Whether the fixes of the issues triages hold did not hold for one report - <paramref name="reporter"/>'s attempt that
        /// began at <paramref name="began"/> in the run's own order - asked of as many triages as a look or a report asks it of
        /// (<see cref="FixesMet"/>, which nothing but this reader makes, as <see cref="FixDidNotHold"/> and a look,
        /// <see cref="Lines"/>, read it too): what which triage holds a report asks (<see cref="FlowCoordinator.HolderOf"/>),
        /// of each triage that may hold one of its issues.
        /// </summary>
        /// <param name="reporter">The step that reported the issue.</param>
        /// <param name="began">Where the attempt that reported it began in the run's own order (<see cref="FlowCoordinator.MetAfter"/>).</param>
        public Func<FlowInstance, bool> FixesMetFor(FlowInstance reporter, long began) => new FixesMet(run, reporter, began).Of;

        /// <summary>
        /// Whether a visit that fixes the issue a triage holds (<see cref="FixSourceOf"/>) ended done before one report's attempt
        /// that met it began (<see cref="FlowCoordinator.MetAfter"/>), for that one report: the reading of a fix that did not hold
        /// (<see cref="FixDidNotHold"/>). The done visits of a fix are read from where it stands, kept
        /// (<see cref="NamedChains.StandingOf"/>), each asked once for the report: what they give - the greatest key a join is
        /// read against of those it met after (<see cref="WithKey"/>) - is kept by the fix's source, which is the report's own,
        /// for a look or a report that asks it of many triages, and a join is read of it (<see cref="GoesWith"/>) - so no triage
        /// asked walks the visits of its fix, the earlier releases' records among them, and what one report's visits gave is
        /// never read for another.
        /// </summary>
        /// <param name="run">The run whose fixes it reads.</param>
        /// <param name="reporter">The step that reported the issue.</param>
        /// <param name="began">Where the attempt that reported it began in the run's own order.</param>
        private sealed class FixesMet(FlowCoordinator run, FlowInstance reporter, long began)
        {
            /// <summary>What each fix's done visits gave for the report, by the fix's source.</summary>
            private readonly Dictionary<FlowInstance, long> _latest = new(ReferenceEqualityComparer.Instance);

            /// <summary>Whether a visit that fixes the issue <paramref name="holder"/>, a triage, holds ended done before the report's attempt began.</summary>
            /// <param name="holder">The triage whose issue's fix it asks of.</param>
            public bool Of(FlowInstance holder)
            {
                if (run.FixSourceOf(holder) is not ({ } source, var joined))
                {
                    return false;
                }

                if (!_latest.TryGetValue(source, out var latest))
                {
                    latest = 0;

                    foreach (var visit in Work.Each(run.Chains.StandingOf(source).Done))
                    {
                        if (run.MetAfter(visit, reporter, began))
                        {
                            latest = Math.Max(latest, run.WithKey(visit));
                        }
                    }

                    _latest[source] = latest;
                }

                // A key is 1 at the least: 0 says no done visit was met after.
                return latest > 0 && (joined is null || GoesWith(latest, joined.EndedIn));
            }
        }
    }
}
