using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What stands for an issue in this run: the one owner of which triage holds it - found by any id it is told by, or by the
/// issue itself, its title at its place - of where the repeats and joins of it end, and of what an urgent one needs there.
/// The door, the end of every triage, the settling of named issues and a resume all ask it.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The member of a triage's output that keeps what it answered, where it repeats another instead and that one is fixed for it though nothing is urgent.</summary>
    private const string AnsweredItself = "answered";

    /// <summary>What stands for each issue, as last read (<see cref="IssuesStanding"/>).</summary>
    private readonly StandingIssues _stands = new();

    /// <summary>The triages that turned, each for itself or for a visit of its fix, since what stands was last read.</summary>
    private readonly HashSet<FlowInstance> _standsTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// What stands for each issue, kept as the run stands: every triage is read by <see cref="StandsAs"/> alone, again where
    /// what it reads turned (<see cref="NamedAround"/>) - a triage a session reads back is told as turned, so a resume makes it
    /// as the session that ended kept it.
    /// </summary>
    private StandingIssues IssuesStanding
    {
        get
        {
            if (_standsTurned.Count > 0)
            {
                foreach (var triage in NamedAround(_standsTurned))
                {
                    var held = StandsAs(triage);

                    // Whatever became of the triage since: one that asks, or was fixed after all, said so too.
                    if ((triage.State == FlowInstanceState.Done || IsAsked(triage)) && triage.Issue is { } issue && RepeatedOf(triage)?.Issue is { } another)
                    {
                        _stands.AreOne(issue.Key(), another.Key());
                    }

                    _stands.Read(triage, held, held is null ? default : HoldsBy(held), held is null ? 0 : FirstFixedIn(held), held is not null && _kept.Names(triage) && Urgent(triage));
                }

                _standsTurned.Clear();
            }

            return _stands;
        }
    }

    /// <summary>
    /// The triage that holds the issue <paramref name="triage"/> was raised for, read from the run's state: the end of what it
    /// repeats (<see cref="HolderNow"/>), itself where it repeats none - one that decided on it, or asks a person of it. Null
    /// where none does: being triaged, failed, skipped, never run, unproven, or owed a triage of its own again.
    /// </summary>
    private FlowInstance? StandsAs(FlowInstance triage)
    {
        if (!IsTriage(triage) || !ReferenceEquals(_instances.GetValueOrDefault(triage.Id), triage))
        {
            return null;
        }

        return IsAsked(triage) ? triage
            : triage.State == FlowInstanceState.Done
                && HolderNow(triage) is { } held
                && (IsAsked(held) || (held.State == FlowInstanceState.Done && CourseOf(held) != "unproven" && !OwesATriageOfItsOwn(held, out _)))
                    ? held
                    : null;
    }

    /// <summary>
    /// The triage that holds the issue <paramref name="id"/> names - itself a triage's spelling, or the id the run's list or its
    /// next round tells it by; null where no triage of this run does.
    /// </summary>
    /// <param name="id">An id an answer names, or a look gave.</param>
    private FlowInstance? StandsUnder(string id)
        => HeldBySpelling(id) is { } triage && IsTriage(triage) ? triage : _tally.Of(id)?.Triage;

    /// <summary>How <paramref name="held"/>, a triage that holds an issue, does.</summary>
    private Holding HoldsBy(FlowInstance held)
        => IsAsked(held) ? Holding.Asked
            : NeedsAFix(held) ? OnlyListed(held) ? Holding.Listed : Holding.Decided
            : NeedsAFix(FixedBy(held)) ? Holding.JoinsOneWithoutAFix
            : Holding.Fix;

    /// <summary>Where in the run's own order the fix <paramref name="held"/> leads to was first done; <see cref="long.MaxValue"/> while none of it was, or nothing is having it fixed.</summary>
    private long FirstFixedIn(FlowInstance held)
        => FixSourceOf(held) is ({ } source, var joined)
            && !IsWorkaround(source)
            && Chains.StandingOf(source).DoneAfter(joined?.EndedIn ?? long.MinValue) is { FirstEnded: > 0 and var first }
                ? first
                : long.MaxValue;

    /// <summary>
    /// The triage whose decision stands for the issue of <paramref name="triage"/> - the same title at the same place - found by
    /// any triage that title reached it by, its own, a repeat's or a join's: the newest that has nothing fixed, or whose fix is
    /// at work or held for <paramref name="triage"/>'s report. One whose fix did not hold for it is passed over, and what was
    /// decided before stands; and so is a join that waits on <paramref name="triage"/> itself, which holds nothing for it. Null
    /// for none.
    /// </summary>
    /// <param name="triage">A triage, its answer given.</param>
    private FlowInstance? StandsBeside(FlowInstance triage)
    {
        if (triage.Issue is not { } issue)
        {
            return null;
        }

        FlowInstance? stands = null;

        foreach (var by in Enum.GetValues<Holding>())
        {
            // Of the fixes the one first done last, or at work: where that was done before this report's attempt began, so was every other.
            if (IssuesStanding.Of(issue.Key(), by).FirstOrDefault(held => !ReferenceEquals(held, triage) && !ReferenceEquals(FixedBy(held), triage)) is { } held
                && (by != Holding.Fix || !DidNotHoldFor(held, triage))
                && (stands is null || held.MadeAt > stands.MadeAt))
            {
                stands = held;
            }
        }

        return stands;
    }

    /// <summary>
    /// Whether the fix <paramref name="held"/> leads to was done before the attempt that reported <paramref name="triage"/>'s
    /// issue began, so it did not hold for it: one look at what is kept of the fix, and the walk of its visits only for a report
    /// a record written before the order was kept says no place of.
    /// </summary>
    private bool DidNotHoldFor(FlowInstance held, FlowInstance triage)
        => triage.ReportedIn is > 0 ? FixedBeforeItWasMet(held, triage) : triage.RaisedBy is { } reporter && IssuesTaken.FixDidNotHold(held, reporter, triage.ReportedIn);

    /// <summary>The triage whose fix <paramref name="held"/>, one that holds an issue, goes with: the one its join leads to, else itself.</summary>
    private FlowInstance FixedBy(FlowInstance held)
        => held.State == FlowInstanceState.Done && CourseOf(held) == JoinCourse && RootOf(held) is { } root ? root : held;

    /// <summary>
    /// Has the answer of <paramref name="triage"/> name what stands for its issue, before it ends. A repeat names the triage
    /// itself, whichever id it was told by (<see cref="NameTheTriage"/>); what else its own title stands under is
    /// settled as that turns (<see cref="SettleWhatStands"/>), never kept with it. One that would have the issue fixed, asked
    /// about, listed or put off, where another triage holds it, repeats that one - save one that asks where a triage alone listed it, which then follows what the person decides - so an issue is never fixed under one triage and kept as decided under another. And one that stops
    /// its step, or is critical, is fixed where nothing of this run holds it, though its answer asks a person or lists it; a
    /// <c>next</c>, which only an older workflow answers, goes to the next round all the same.
    /// <para>
    /// Two fixes of one issue are left as they are: the later waits for the visit at work, and its own is told what that built
    /// (<see cref="BuiltBefore"/>).
    /// </para>
    /// </summary>
    /// <param name="triage">The triage, its answer read back (<see cref="TriageRefusal"/>), before it ends.</param>
    private void NameWhatStands(FlowInstance triage)
    {
        NameTheTriage(triage, readBack: false);
        var course = CourseOf(triage);

        if (course is not ("fix" or AskCourse or "list" or "next"))
        {
            return;
        }

        if (DuplicateOf(triage) is { } id && StandsUnder(id) is { Issue: { } another } named && triage.Issue is { } issue)
        {
            // Another course, and it says which issue it is all the same: what stands for that one stands for it.
            triage.Output = With(triage.Output!, ("duplicates", named.Spelling));
            IssuesStanding.AreOne(issue.Key(), another.Key());
        }

        // What a triage alone listed, or put off, holds nothing for one that would ask a person, whom nobody asked yet.
        if (StandsBeside(triage) is { } stands
            && (course != "fix" || NeedsAFix(FixedBy(stands)))
            && (course != AskCourse || Urgent(triage) || !OnlyListed(FixedBy(stands))))
        {
            triage.Output = course == "fix" && !Urgent(triage) && OnlyListed(FixedBy(stands))
                ? With(triage.Output!, ("course", "duplicate"), ("duplicates", stands.Spelling), (AnsweredItself, "fix"))
                : With(triage.Output!, ("course", "duplicate"), ("duplicates", stands.Spelling));
        }
        else if (Urgent(triage) && course is AskCourse or "list")
        {
            triage.Output = With(triage.Output!, ("course", "fix"));
        }
    }

    /// <summary>
    /// Has a repeat's answer name the triage that holds the issue, where it names it by the id the run's list or its next round
    /// tells it by, so every chain of names is one of triages; and one that is urgent and repeats an issue no triage of this run
    /// holds, or one that ended unproven, is fixed itself. Of a triage before it ends, and of one a session reads back,
    /// whose answer is what it ended with: what another could not prove since has had it triaged again already
    /// (<see cref="OwesATriageOfItsOwn"/>).
    /// </summary>
    /// <param name="triage">The triage.</param>
    /// <param name="readBack">Whether a session reads it back, ended.</param>
    private void NameTheTriage(FlowInstance triage, bool readBack)
    {
        if (CourseOf(triage) != "duplicate")
        {
            return;
        }

        if (DuplicateOf(triage) is { } id && StandsUnder(id) is { } named)
        {
            if (!readBack && Urgent(triage) && HolderNow(named) is { } held && IsUnproven(held))
            {
                // What another could not prove holds nothing for one that did, and stops a step or is critical.
                triage.Output = With(triage.Output!, ("course", "fix"));
            }
            else if (named.Spelling != id)
            {
                triage.Output = With(triage.Output!, ("duplicates", named.Spelling));
            }
        }
        else if (Urgent(triage))
        {
            triage.Output = With(triage.Output!, ("course", "fix"));
        }
    }

    /// <summary>
    /// Settles, of each issue whose holders turned since the last settling (<see cref="StandingIssues.TakeTurned"/>), what no
    /// one triage's end decides, for a repeat or a join may bring two that hold it together at any time:
    /// <list type="bullet">
    /// <item>one a person is still asked of follows the fix another of it leads to, at work or made since it was met; else what
    /// a person decided of another of it; else the question asked of it first - its question withdrawn, kept with why;</item>
    /// <item>one a triage alone listed, or put off, follows a fix of the issue made since, else what was decided of it, else the
    /// question asked of it (<see cref="FollowWhatIsAsked"/>);</item>
    /// <item>one decided on that has nothing fixed is fixed after all, where a repeat or a join of the issue stops a step or is
    /// critical, whatever that one named (<see cref="FixTheIssueFor"/>).</item>
    /// </list>
    /// Read from what stands then, and nothing of it kept as decided: so whatever turns is settled again, in this session or a
    /// later one, at the cost of the issues that turned.
    /// </summary>
    /// <returns>Whether anything turned by it.</returns>
    private bool SettleWhatStands()
    {
        var settled = false;

        foreach (var issue in IssuesStanding.TakeTurned())
        {
            foreach (var asked in IssuesStanding.Of(issue, Holding.Asked).ToList())
            {
                if (EndsHere)
                {
                    return settled;
                }

                settled |= FollowWhatStands(issue, asked);
            }

            foreach (var listed in IssuesStanding.Of(issue, Holding.Listed).ToList())
            {
                if (EndsHere)
                {
                    return settled;
                }

                settled |= FollowWhatIsAsked(issue, listed);
            }

            foreach (var urgent in IssuesStanding.UrgentOf(issue))
            {
                if (EndsHere)
                {
                    return settled;
                }

                // One that leads elsewhere, to a fix that was not done before the one decided on was met.
                if (StandsAs(urgent) is { } leads
                    && new[] { Holding.Decided, Holding.Listed }.SelectMany(by => IssuesStanding.Of(issue, by)).FirstOrDefault(held => !ReferenceEquals(held, leads) && !ReferenceEquals(held, FixedBy(leads)) && !DidNotHoldFor(leads, held)) is { } decided)
                {
                    settled |= FixTheIssueFor(urgent, decided);
                    break;
                }
            }
        }

        return settled;
    }

    /// <summary>Has <paramref name="asked"/>, which asks a person of <paramref name="issue"/>, follow what else stands for it (<see cref="SettleWhatStands"/>), where anything does. Whether it did.</summary>
    private bool FollowWhatStands((string Title, string Where) issue, FlowInstance asked)
    {
        bool Another(FlowInstance held) => !ReferenceEquals(held, asked) && !ReferenceEquals(FixedBy(held), asked);

        var (held, why) = IssuesStanding.Of(issue, Holding.Fix).FirstOrDefault(Another) is { } fix && !DidNotHoldFor(fix, asked)
            ? (fix, $"what it asks about is what '{TitleOf(FixedBy(fix))}' ('{FixedBy(fix).Spelling}') is, or has its cause, which was sent to be fixed: one fix settles both.")
            : IssuesStanding.Of(issue, Holding.Decided).FirstOrDefault(Another) is { } decided
                ? (decided, $"what it asks about is what '{TitleOf(decided)}' ('{decided.Spelling}') is, which was decided on already: that stands for both.")
                : IssuesStanding.Of(issue, Holding.Asked).LastOrDefault(Another) is { } first && first.MadeAt < asked.MadeAt
                    ? (first, $"what it asks about is what '{TitleOf(first)}' ('{first.Spelling}') is, which was asked about already: one answer settles both.")
                    : (null, string.Empty);

        if (held is null)
        {
            return false;
        }

        WithdrawTheAskOf(asked, why);
        EndTriageWith(asked, "duplicate", ("duplicates", held.Spelling));
        return true;
    }

    /// <summary>
    /// Has <paramref name="listed"/>, whose issue a triage alone listed or put off, repeat the one that has it fixed, decided or
    /// asked about since (<see cref="SettleWhatStands"/>): it is told by the id it had still, and what becomes of that one is
    /// what became of it. Whether it did.
    /// </summary>
    private bool FollowWhatIsAsked((string Title, string Where) issue, FlowInstance listed)
    {
        bool Another(FlowInstance held) => !ReferenceEquals(held, listed) && !ReferenceEquals(FixedBy(held), listed);

        var follows = IssuesStanding.Of(issue, Holding.Fix).FirstOrDefault(Another) is { } fix && !DidNotHoldFor(fix, listed) ? fix
            : IssuesStanding.Of(issue, Holding.Decided).FirstOrDefault(Another) ?? IssuesStanding.Of(issue, Holding.Asked).LastOrDefault(Another);

        if (follows is null)
        {
            return false;
        }

        var at = _tally.PlaceOf(listed)!.Value;
        var was = CourseOf(listed)!;
        Record(FlowChangeKind.Step, listed, detail: $"its issue, {(was == "next" ? "sent to the next round" : "listed")} before, is what '{follows.Spelling}' holds: what becomes of that one is what becomes of it");
        listed.Output = With(listed.Output!, ("course", "duplicate"), ("duplicates", follows.Spelling), (WasCourse, was));

        if (_nextRound.Of(_tally[at].Id) is { SettledBy: null } owed)
        {
            PutNextIssue(owed with { SettledBy = listed.Id });
        }

        _tally[at] = SettledTally(listed, "duplicate");
        ChainsTurned(listed);
        WriteStepRecordOf(listed);
        return true;
    }

    /// <summary>Withdraws the question a person is asked of <paramref name="asked"/>'s issue, where it stands open, kept with why (<see cref="FlowQuestion.WithdrawnFor"/>).</summary>
    private void WithdrawTheAskOf(FlowInstance asked, string why)
    {
        if (OpenAskOf(asked) is { } question)
        {
            QuestionOf(question)!.WithdrawnFor(why);
            Record(FlowChangeKind.Step, asked, detail: $"its question '{question}' is withdrawn: {why}");
            Withdraw(question);
        }
    }

    /// <summary>
    /// Whether the issue <paramref name="triage"/> holds is to be fixed by its solution once one that stops a step, or is
    /// critical, comes of it, for nothing has it fixed so: a person is asked about it, a workaround of it is waiting, at work or
    /// built, or it ended listed, sent to the next round, ignored, here or in an earlier run, or planned.
    /// </summary>
    private bool NeedsAFix(FlowInstance triage)
        => IsAsked(triage)
            || (IsWorkaround(triage) && (triage.State == FlowInstanceState.Done || triage.WaitingQuestion is not null))
            || (triage.State == FlowInstanceState.Done && (CourseOf(triage) is IgnoreCourse or FlowQuestions.Plan or "list" or "next" || RepeatsNothingHeld(triage)));

    /// <summary>Whether <paramref name="triage"/> ended with its issue listed or sent to the next round, which no person decided.</summary>
    private static bool OnlyListed(FlowInstance triage) => triage.State == FlowInstanceState.Done && CourseOf(triage) is "list" or "next";

    /// <summary>
    /// The issue <paramref name="named"/> repeats or joins that has to be fixed for it, for <paramref name="named"/>'s own
    /// stops a step or is critical (<see cref="Urgent(FlowInstance)"/>) and nothing else has it fixed
    /// (<see cref="NeedsAFix"/>): the triage its chain of repeats and joins ends at, wherever a repeat of a join, or of one
    /// triaged again on its own, leads. Null where there is none, and for one owed a triage of its own again
    /// (<see cref="OwesATriageOfItsOwn"/>), a join and a repeat alike: that triage reads what stands itself. The one owner of what an urgent repeat needs of the issue it
    /// names: a fix, never the decision alone that settles any other. And one that answered <c>fix</c> of an issue only listed, or put
    /// off, has it fixed though nothing is urgent: only a person's decision outranks a fix.
    /// </summary>
    /// <param name="named">A triage that ended done naming another's issue.</param>
    private FlowInstance? ToFixFor(FlowInstance named)
    {
        var urgent = Urgent(named);

        if ((!urgent && TextOf(named.Output?[AnsweredItself]) != "fix") || OwesATriageOfItsOwn(named, out _))
        {
            return null;
        }

        // The triage that holds the issue now: a repeat's by the one owner of what settles it, and from there - or from the
        // join itself - the one its fix waits on.
        var held = CourseOf(named) == JoinCourse ? named : RepeatSettledBy(named);
        var joins = held is { State: FlowInstanceState.Done } && CourseOf(held) == JoinCourse;
        var taken = joins ? RootOf(held!) : held;

        // One a join waits on that ended without a fix gives the join a triage of its own, which holds its issue from then.
        return taken is not null && NeedsAFix(taken) && (!joins || IsAsked(taken) || IsWorkaround(taken)) && (urgent || OnlyListed(taken)) ? taken : null;
    }

    /// <summary>
    /// Whether <paramref name="triage"/> answered that its issue repeats one no triage of this run holds - ignored in an earlier
    /// run, or listed by an entry that names no triage: it holds the issue itself, for every repeat of it.
    /// </summary>
    private bool RepeatsNothingHeld(FlowInstance triage)
        => CourseOf(triage) == "duplicate" && RepeatedOf(triage) is null;

    /// <summary>
    /// Whether <paramref name="triage"/>'s issue stops the step that reported it: its answer says so, and the step's own report
    /// did. The run waits and sends back by the report, so what only the answer says of it holds nothing. The one reader of it.
    /// </summary>
    private static bool Blocks(FlowInstance triage) => FlowBlocker.In(triage.Output) && triage.Issue is { Blocks: true };

    /// <summary>
    /// Whether <paramref name="triage"/>'s answer says its issue stops the step that reported it (<see cref="Blocks"/>), or is
    /// critical: it is fixed in the run, and nobody is asked.
    /// </summary>
    private static bool Urgent(FlowInstance triage) => Urgent(triage.Output, triage.Issue);

    /// <inheritdoc cref="Urgent(FlowInstance)"/>
    private static bool Urgent(JsonNode? answer, FlowPreExistingReport? issue)
        => IsCritical(answer) || (FlowBlocker.In(answer) && issue is { Blocks: true });

    /// <summary>Whether <paramref name="answer"/>, a triage's, says its issue is critical.</summary>
    private static bool IsCritical(JsonNode? answer) => answer?["critical"] is JsonValue said && said.TryGetValue<bool>(out var holds) && holds;

    /// <summary>
    /// What was built of the issue <paramref name="source"/> has fixed by <paramref name="raised"/>, a visit of the recovery,
    /// before that visit (<see cref="LastFixBefore"/>): by the fix another step the issue stopped was given while this one
    /// waited, under whichever title, or as the workaround its solution follows. The visit, the triage it was for, what it built, whether that was a workaround, and the remedy items its
    /// checks read. Null where nothing was, for an issue met again after its fix, which did not hold, and for a join, told what the
    /// fix it joined did (<see cref="JoinedFixOf"/>).
    /// </summary>
    private JsonObject? BuiltBefore(FlowInstance source, FlowInstance? raised)
    {
        if (raised is null
            || !IsRecovery(raised)
            || CourseOf(source) == JoinCourse
            || IssueSentToFix(source) is not { } issue
            || source.RaisedBy is not { } reporter
            || LastFixBefore(issue, raised) is not { RaisedBy: { } built } visit)
        {
            return null;
        }

        var worked = IsWorkaround(built) || IsOfTheWorkaround(built, visit);

        return !worked && MetAfter(visit, reporter, source.ReportedIn)
            ? null
            : new JsonObject
            {
                ["visit"] = visit.Spelling,
                ["triage"] = built.Spelling,
                ["solution"] = (worked ? TextOf(built.Output?[FlowQuestions.Workaround]?["does"]) : TextOf(built.Output?["solution"])) ?? string.Empty,
                ["workaround"] = worked,
                ["items"] = new JsonArray([.. CheckedItemsOf(visit).Select(item => item?.DeepClone())]),
            };
    }

    /// <summary>How a triage holds an issue.</summary>
    private enum Holding
    {
        /// <summary>It is being fixed by its solution, or was: by its own fix, or the one it joined.</summary>
        Fix,

        /// <summary>A person is asked of it.</summary>
        Asked,

        /// <summary>It was decided on, here or in an earlier run, and nothing has it fixed by its solution.</summary>
        Decided,

        /// <summary>A triage alone listed it, or put it off.</summary>
        Listed,

        /// <summary>It joined one that nothing has fixed by its solution.</summary>
        JoinsOneWithoutAFix,
    }

    /// <summary>Which triages hold each issue, by every triage of it that leads there: kept for the coordinator, which alone reads one (<see cref="StandsAs"/>).</summary>
    private sealed class StandingIssues
    {
        /// <summary>What is kept of each issue, by its title at its place: one for every title a repeat said to be another's issue.</summary>
        private readonly Dictionary<(string Title, string Where), OneIssue> _of = [];

        /// <summary>For each triage that leads to one: that one.</summary>
        private readonly Dictionary<FlowInstance, FlowInstance> _by = new(ReferenceEqualityComparer.Instance);

        /// <summary>The issues a triage of which was read since they were last taken, in the order read.</summary>
        private List<(string Title, string Where)> _turned = [];

        /// <summary>
        /// Keeps <paramref name="issue"/> and <paramref name="another"/> as one, for a triage said the one repeats the other: what
        /// holds either holds both, and stays so whatever becomes of that triage. What is kept of the fewer titles and triages
        /// goes over to the other, so what is kept once moves the fewer times the more there is of it.
        /// </summary>
        /// <param name="issue">An issue, by its title at its place.</param>
        /// <param name="another">The one it repeats.</param>
        public void AreOne((string Title, string Where) issue, (string Title, string Where) another)
        {
            Work.Step();
            var (into, from) = (StandingOf(issue), StandingOf(another));

            if (ReferenceEquals(into, from))
            {
                return;
            }

            if (into.Size < from.Size)
            {
                (into, from) = (from, into);
            }

            foreach (var title in Work.Each(from.Titles))
            {
                _of[title] = into;
            }

            into.TakeOver(from);
            _turned.Add(issue);
        }

        /// <summary>The triages that hold <paramref name="issue"/> as <paramref name="by"/> says: the one whose fix was first done last, or is at work, first, then the newest.</summary>
        public IEnumerable<FlowInstance> Of((string Title, string Where) issue, Holding by) => _of.TryGetValue(issue, out var kept) ? kept.Of(by) : [];

        /// <summary>The first repeat or join of <paramref name="issue"/> that stops a step or is critical and leads to each triage that holds it; none where nothing of the issue is decided on or listed.</summary>
        public IReadOnlyList<FlowInstance> UrgentOf((string Title, string Where) issue)
        {
            if (!_of.TryGetValue(issue, out var kept) || (!kept.Any(Holding.Decided) && !kept.Any(Holding.Listed)))
            {
                return [];
            }

            Work.Step();
            return [.. Work.Each(kept.Urgent).DistinctBy(triage => _by[triage].MadeAt)];
        }

        /// <summary>The issues whose holders may have turned since this was last asked, each once, by one title of it.</summary>
        public IReadOnlyList<(string Title, string Where)> TakeTurned()
        {
            var turned = _turned;
            _turned = [];
            return [.. turned.DistinctBy(StandingOf)];
        }

        /// <summary>The triage <paramref name="triage"/> leads to, as kept; null for none.</summary>
        public FlowInstance? By(FlowInstance triage) => _by.GetValueOrDefault(triage);

        /// <summary>Keeps what <paramref name="triage"/> leads to, and how that one holds the issue, in the place of what it did.</summary>
        /// <param name="triage">A triage that turned.</param>
        /// <param name="held">The triage that holds its issue; null for none.</param>
        /// <param name="by">How that one holds it.</param>
        /// <param name="firstFixedIn">Where its fix was first done.</param>
        /// <param name="urgent">Whether <paramref name="triage"/> names another's issue, and stops a step or is critical.</param>
        public void Read(FlowInstance triage, FlowInstance? held, Holding by, long firstFixedIn, bool urgent)
        {
            Work.Step();

            if (triage.Issue is not { } issue)
            {
                return;
            }

            var key = issue.Key();
            var kept = StandingOf(key);
            _turned.Add(key);

            if (_by.Remove(triage, out var was))
            {
                _ = kept.Urgent.Remove(triage);
                kept.Leave(was);
            }

            if (held is not null)
            {
                // However it was read to hold before, through another of its triages: it holds one way at a time.
                _by[triage] = held;
                kept.Lead(new(held, by, firstFixedIn));

                if (urgent)
                {
                    _ = kept.Urgent.Add(triage);
                }
            }
        }

        private OneIssue StandingOf((string Title, string Where) issue) => _of.TryGetValue(issue, out var kept) ? kept : _of[issue] = new(issue);
    }

    /// <summary>A triage that holds an issue, how it does, and where its fix was first done.</summary>
    private readonly record struct Held(FlowInstance Triage, Holding By, long FirstFixedIn);

    /// <summary>What is kept of one issue: the triages that hold it, and those of it that stop a step or are critical.</summary>
    private sealed class OneIssue((string Title, string Where) issue)
    {
        /// <summary>For each way to hold the issue: the triages that do, by where the fix of each was first done, then by when the run made each.</summary>
        private readonly SortedSet<Held>[] _of = [.. Enum.GetValues<Holding>().Select(_ => new SortedSet<Held>(Comparer<Held>.Create((one, other) => (one.FirstFixedIn, one.Triage.MadeAt).CompareTo((other.FirstFixedIn, other.Triage.MadeAt)))))];

        /// <summary>For each triage that holds the issue: how it does, and how many of the issue's triages lead there.</summary>
        private readonly Dictionary<FlowInstance, (Held Held, int Leading)> _holds = new(ReferenceEqualityComparer.Instance);

        /// <summary>Every title of the issue, at its place.</summary>
        public List<(string Title, string Where)> Titles { get; } = [issue];

        /// <summary>The issue's repeats and joins that stop a step or are critical, by when the run made each.</summary>
        public SortedSet<FlowInstance> Urgent { get; } = new(Comparer<FlowInstance>.Create((one, other) => one.MadeAt.CompareTo(other.MadeAt)));

        /// <summary>How many titles and triages are kept.</summary>
        public int Size => Titles.Count + _holds.Count + Urgent.Count;

        public bool Any(Holding by) => _of[(int)by].Count > 0;

        public IEnumerable<FlowInstance> Of(Holding by)
        {
            foreach (var held in _of[(int)by].Reverse())
            {
                Work.Step();
                yield return held.Triage;
            }
        }

        /// <summary>One more of the issue's triages leads to <paramref name="held"/>, which holds it as given.</summary>
        public void Lead(Held held, int leading = 1) => Hold(held, (_holds.TryGetValue(held.Triage, out var kept) ? kept.Leading : 0) + leading);

        /// <summary>One of the issue's triages leads to <paramref name="triage"/> no more.</summary>
        public void Leave(FlowInstance triage) => Hold(_holds[triage].Held, _holds[triage].Leading - 1);

        /// <summary>Takes over what is kept of <paramref name="other"/>, which is the same issue.</summary>
        public void TakeOver(OneIssue other)
        {
            Titles.AddRange(other.Titles);
            Urgent.UnionWith(Work.Each(other.Urgent));

            foreach (var (held, leading) in Work.Each(other._holds.Values))
            {
                Lead(held, leading);
            }
        }

        private void Hold(Held held, int leading)
        {
            if (_holds.Remove(held.Triage, out var before))
            {
                _ = _of[(int)before.Held.By].Remove(before.Held);
            }

            if (leading > 0)
            {
                _holds[held.Triage] = (held, leading);
                _ = _of[(int)held.By].Add(held);
            }
        }
    }
}
