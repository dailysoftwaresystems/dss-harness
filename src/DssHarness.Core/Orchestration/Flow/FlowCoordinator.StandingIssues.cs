using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// What stands for an issue in this run: the one owner of which triage holds it - found by any id it is told by, or by the
/// issue itself, its title at its place - of where the repeats and joins of it end, and of what an urgent one needs there.
/// The door, the end of every triage, the settling of named issues and a resume all ask it.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The member of a triage's output that keeps what it answered of an issue it proved, <c>fix</c> or <c>ask</c>, where it repeats another instead: that one is fixed for a <c>fix</c> where a triage alone had listed it (<see cref="ToFixFor"/>), and either is triaged again where that one is not proved (<see cref="ProvedItself"/>).</summary>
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

                    KeepAsOne(_stands, triage);
                    _stands.Read(triage, held, held is null ? default : HoldsBy(held), held is null ? 0 : FirstFixedIn(held), held is not null && _kept.Names(triage) && Urgent(triage));
                }

                _standsTurned.Clear();
            }

            return _stands;
        }
    }

    /// <summary>The member of a triage's output that keeps the triage its answer named as holding its issue, where the output names another since: what it said its issue is stays said.</summary>
    private const string SaidToBe = "saidToBe";

    /// <summary>
    /// What the output of <paramref name="triage"/> says where its issue follows <paramref name="held"/>'s: that one's
    /// spelling, and beside it the triage its answer named first, where that is another (<see cref="SaidToBe"/>).
    /// </summary>
    private static (string Name, JsonNode? Value)[] Following(FlowInstance triage, FlowInstance held)
        => DuplicateOf(triage) is { } said && said != held.Spelling && triage.Output?[SaidToBe] is null
            ? [("duplicates", held.Spelling), (SaidToBe, said)]
            : [("duplicates", held.Spelling)];

    /// <summary>Keeps in <paramref name="stands"/> that the issue of <paramref name="triage"/> is the one its answer said it is, whatever became of it since: one that asks, that was fixed after all, or whose fix a person gave up, said so too.</summary>
    private void KeepAsOne(StandingIssues stands, FlowInstance triage)
    {
        if ((triage.State is FlowInstanceState.Done or FlowInstanceState.Skipped || IsAsked(triage)) && triage.Issue is { } issue && RepeatedOf(triage) is var repeated)
        {
            var first = TextOf(triage.Output?[SaidToBe]) is { } said ? HeldBySpelling(said) : null;

            foreach (var another in new[] { first, repeated })
            {
                if (another is { Issue: { } its } && IsTriage(another))
                {
                    stands.AreOne(issue.Key(), its.Key());
                }
            }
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

    /// <summary>
    /// How <paramref name="held"/>, a triage that holds an issue, does (<see cref="Holding"/>). A join does as the issue it joined
    /// is settled: by its fix, or by the workaround a person decided on; and while that one is being triaged, or asked of a person,
    /// it waits, and holds nothing for another yet.
    /// </summary>
    private Holding HoldsBy(FlowInstance held)
    {
        var root = FixedBy(held);

        return ReferenceEquals(root, held)
            ? IsAsked(held) ? Holding.Asked
                : OnlyListed(held) ? Holding.Listed
                : NeedsAFix(held) ? Holding.Decided
                : FixOfIts(held)
            : root.State != FlowInstanceState.Done || OnlyListed(root) ? Holding.Waits
                : NeedsAFix(root) ? Holding.Decided
                : FixOfIts(root);
    }

    /// <summary>
    /// How the fix of the issue <paramref name="root"/> sent to be fixed holds it: the one reading of it. On its way, being built or
    /// built, it is fixed; given up, with nothing of it still to come and nothing built, it holds nothing for another.
    /// </summary>
    private Holding FixOfIts(FlowInstance root) => FateOf(root) == IssueFate.NotFixed ? Holding.GivenUp : Holding.Fix;

    /// <summary>Where in the run's own order the fix <paramref name="held"/> leads to was first done; <see cref="long.MaxValue"/> while none of it was, or nothing is having it fixed.</summary>
    private long FirstFixedIn(FlowInstance held)
        => FixSourceOf(held) is ({ } source, var joined)
            && !IsWorkaround(source)
            && Chains.StandingOf(source).DoneAfter(joined?.EndedIn ?? long.MinValue) is { FirstEnded: > 0 and var first }
                ? first
                : long.MaxValue;

    /// <summary>
    /// What stands for the issue of <paramref name="triage"/> beside it - under any title a triage said is that issue - and how:
    /// the one table every reader asks (<see cref="StandingIssues.Beside"/>), for nothing else tells which triages hold an issue. The first that is there of a fix that holds for its report, on its way, at work or done; what a person
    /// decided; an open question; for one that stops a step or is critical, a join that waits, whose issue is then fixed for it; and
    /// what a triage alone listed or put off (<see cref="Holding"/>), whichever was made later.
    /// Within one of these the newest, and of the questions the one asked first. One whose fix did not hold for the report is passed
    /// over, and so is a join that leads to <paramref name="triage"/> itself. Null for none.
    /// </summary>
    /// <param name="triage">A triage, its answer given.</param>
    /// <param name="fixes">Whether a fix stands for it: not for one that would be started beside it, which a person's decision stands before whatever is being built.</param>
    private (FlowInstance Held, Holding By)? StandsBeside(FlowInstance triage, bool fixes = true)
    {
        if (triage.Issue is not { } issue)
        {
            return null;
        }

        return IssuesStanding.Beside(
            issue.Key(),
            another: held => !ReferenceEquals(held, triage) && !ReferenceEquals(FixedBy(held), triage),
            holds: fix => !DidNotHoldFor(fix, triage),
            fixes,
            urgent: Urgent(triage));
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

        var stands = StandsBeside(triage);

        // What a triage alone listed, or put off, holds nothing for one that would ask a person, whom nobody asked yet; and two
        // fixes of an issue two steps stopped on stay two, save where a person had decided on it and nothing is urgent.
        if (stands is var (held, by)
            && !(by == Holding.Listed && course == AskCourse && !Urgent(triage))
            && !(by == Holding.Fix && course == "fix" && (Urgent(triage) || (triage.Issue is { Blocks: true } && StandsBeside(triage, fixes: false) is not { By: Holding.Decided }))))
        {
            triage.Output = course is "fix" or AskCourse
                ? With(triage.Output!, [("course", "duplicate"), .. Following(triage, held), (AnsweredItself, course)])
                : With(triage.Output!, [("course", "duplicate"), .. Following(triage, held)]);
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
            foreach (var open in IssuesStanding.MayFollow(issue))
            {
                if (EndsHere)
                {
                    return settled;
                }

                settled |= IsAsked(open) ? FollowWhatStands(open) : OnlyListed(open) && FollowWhatIsAsked(open);
            }

            // An urgent repeat or join of the issue that leads to a fix, which was not done before the one decided on was met: of
            // those fixes the one first done last, or at work, for where that was, so was every other.
            if (!EndsHere
                && IssuesStanding.OverruledBy(issue, (held, leads) => !ReferenceEquals(held, leads) && !ReferenceEquals(FixedBy(held), FixedBy(leads))) is var (urgent, leads, decided)
                && !DidNotHoldFor(leads, decided))
            {
                settled |= FixTheIssueFor(urgent, FixedBy(decided));
            }
        }

        return settled;
    }

    /// <summary>Has <paramref name="asked"/>, which asks a person of its issue, follow what else stands for it (<see cref="StandsBeside"/>), where anything does but a question asked after it, or what is only listed. Whether it did.</summary>
    private bool FollowWhatStands(FlowInstance asked)
    {
        if (StandsBeside(asked) is not var (held, by) || by == Holding.Listed || (by == Holding.Asked && held.MadeAt > asked.MadeAt))
        {
            return false;
        }

        var why = by switch
        {
            Holding.Fix => $"what it asks about is what '{TitleOf(FixedBy(held))}' ('{FixedBy(held).Spelling}') is, or has its cause, which was sent to be fixed: one fix settles both.",
            Holding.Decided => $"what it asks about is what '{TitleOf(FixedBy(held))}' ('{FixedBy(held).Spelling}') is, or has its cause, which was decided on already: that stands for both.",
            _ => $"what it asks about is what '{TitleOf(held)}' ('{held.Spelling}') is, which was asked about already: one answer settles both.",
        };

        WithdrawTheAskOf(asked, why);
        EndTriageWith(asked, "duplicate", [.. Following(asked, held), (AnsweredItself, AskCourse)]);
        return true;
    }

    /// <summary>
    /// Has <paramref name="listed"/>, whose issue a triage alone listed or put off, repeat the one that has it fixed, decided or
    /// asked about since (<see cref="SettleWhatStands"/>): it is told by the id it had still, and what becomes of that one is
    /// what became of it. Whether it did.
    /// </summary>
    private bool FollowWhatIsAsked(FlowInstance listed)
    {
        if (StandsBeside(listed) is not var (follows, by) || by == Holding.Listed)
        {
            return false;
        }

        var at = _tally.PlaceOf(listed)!.Value;
        var was = CourseOf(listed)!;
        Record(FlowChangeKind.Step, listed, detail: $"its issue, {(was == "next" ? "sent to the next round" : "listed")} before, is what '{follows.Spelling}' holds: what becomes of that one is what becomes of it");

        if (_nextRound.Of(_tally[at].Id) is { SettledBy: null } owed)
        {
            PutNextIssue(owed with { SettledBy = listed.Id });
        }

        RepeatFromHere(listed, follows, (WasCourse, was));
        return true;
    }

    /// <summary>
    /// Gives the issue of <paramref name="triage"/>, done, to the recovery where the table lets a new fix of it be made
    /// (<see cref="FixLeave.Asked"/>); else has it repeat what a person decided of its issue, or is asked of it.
    /// </summary>
    /// <param name="triage">A triage that answered <c>fix</c>, or whose join is owed a fix of its own.</param>
    /// <param name="said">What the run's record says as the fix is given; null for nothing.</param>
    private void FixUnlessItStands(FlowInstance triage, string? said = null)
    {
        if (FixLeave.Asked(this, triage, out var follows) is { } leave)
        {
            if (said is not null)
            {
                Record(FlowChangeKind.Step, triage, detail: said);
            }

            FixOf(leave);
            return;
        }

        FollowRatherThanFix(triage, follows!);
    }

    /// <summary>Has <paramref name="triage"/>, whose issue the table gave no leave to fix, repeat <paramref name="follows"/>, which stands before it.</summary>
    private void FollowRatherThanFix(FlowInstance triage, FlowInstance follows)
    {
        Record(FlowChangeKind.Step, triage, detail: $"its issue is given no new fix, for it is what '{follows.Spelling}' holds: what becomes of that one is what becomes of it");
        RepeatFromHere(triage, follows);
    }

    /// <summary>Whether <paramref name="join"/> joined an issue whose fix was done since <paramref name="asked"/>'s was met: that fix is of the asked one's cause too, whose question is then withdrawn for it (<see cref="FollowWhatStands"/>).</summary>
    private bool SharesAFixSince(FlowInstance join, FlowInstance asked)
        => CourseOf(join) == JoinCourse && FixedBy(join) is var root && !ReferenceEquals(root, join) && !DidNotHoldFor(root, asked);

    /// <summary>
    /// The leave to start a fix, which every start takes (<see cref="FixOf"/>): the table's answer for the issue as it stands
    /// (<see cref="Asked"/>), or one of the few reasons a start has none to ask (<see cref="For"/>). Only this type makes one, so a
    /// start that asked nothing, and names no reason, does not compile.
    /// </summary>
    internal sealed class FixLeave
    {
        private FixLeave(FlowInstance of) => Of = of;

        /// <summary>Why a fix is started with the table not asked.</summary>
        public enum For
        {
            /// <summary>A step failed: no issue is fixed, so nothing stands for one.</summary>
            AFailure,

            /// <summary>A person answered that this very fix be made, or made once more.</summary>
            APersonsAnswer,

            /// <summary>The fix was started before, and goes on: its last visit failed and is retried.</summary>
            TheNextVisitOfAFix,

            /// <summary>Another triage of the issue needs it, urgent or the only one that asks for it, as the table was asked for that one (<see cref="ToFixFor"/>, <see cref="StandingIssues.OverruledBy"/>).</summary>
            AnotherOfTheIssue,
        }

        /// <summary>What it lets be fixed.</summary>
        public FlowInstance Of { get; }

        /// <summary>
        /// The leave the table gives a new fix of the issue of <paramref name="triage"/>: none where a person decided of the issue, or
        /// is asked of it, though another fix of it is at work or done - which the issue then follows -, save where it stops a step or is critical, or is itself what a person answered or another needs fixed.
        /// </summary>
        /// <param name="run">The run.</param>
        /// <param name="triage">The triage.</param>
        /// <param name="follows">What stands before a new fix, which the issue then follows; null where leave is given.</param>
        public static FixLeave? Asked(FlowCoordinator run, FlowInstance triage, out FlowInstance? follows)
        {
            follows = !Urgent(triage)
                && triage.Output?[DecidedBy] is null
                && triage.Output?[FixedFor] is null
                && run.StandsBeside(triage, fixes: false) is var (held, by)
                && (by == Holding.Decided || (by == Holding.Asked && !run.SharesAFixSince(triage, held)))
                    ? run.StandsBeside(triage)?.Held ?? held
                    : null;
            return follows is null ? new(triage) : null;
        }

        /// <summary>The leave of a start that has nothing to ask the table.</summary>
        /// <param name="of">What is fixed.</param>
        /// <param name="why">Why.</param>
        public static FixLeave Unasked(FlowInstance of, For why)
            => why == For.AFailure && IsTriage(of) && of.State == FlowInstanceState.Done
                ? throw new InvalidOperationException($"'{of.Spelling}' ended done, and its issue is fixed by leave of what stands for it, never as a failure.")
                : new(of);
    }

    /// <summary>Has <paramref name="triage"/>, done, repeat <paramref name="held"/> from here, in the run's tally and its own record.</summary>
    private void RepeatFromHere(FlowInstance triage, FlowInstance held, params (string Name, JsonNode? Value)[] members)
    {
        triage.Output = With(triage.Output!, [("course", "duplicate"), .. Following(triage, held), .. members]);
        _tally[_tally.PlaceOf(triage)!.Value] = SettledTally(triage, "duplicate");
        ChainsTurned(triage);
        WriteStepRecordOf(triage);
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

    /// <summary>
    /// Whether <paramref name="triage"/>, which repeats another, had proved its issue and answered that it be fixed or asked about,
    /// and <paramref name="root"/>, the end of what it repeats, settles nothing of that. Held against every way a triage's issue
    /// stands or ends, each named here, so none is let pass unsaid: a course the engine does not know throws.
    /// </summary>
    private bool ProvedItself(FlowInstance triage, FlowInstance root)
    {
        if (TextOf(triage.Output?[AnsweredItself]) is not ("fix" or AskCourse))
        {
            return false;
        }

        // Its triage failed, was skipped - its fix given up among them -, never ran or was stopped for good: it says nothing of the
        // issue. One that waits, or runs, may say it yet.
        if (root.State != FlowInstanceState.Done)
        {
            return FateOf(root) == IssueFate.NotFixed;
        }

        return CourseOf(root) switch
        {
            // Its fix is on its way or done; or it ended without one, as a visit a plan update ended does.
            "fix" => FateOf(root) == IssueFate.NotFixed,

            // It could not be proved, which this one did.
            "unproven" => true,

            // A triage alone listed it, or put it off: one that was to be asked still is; one to be fixed has it fixed (ToFixFor).
            "list" or "next" => TextOf(triage.Output![AnsweredItself]) == AskCourse,

            // A person is asked of it, or decided on it, in this run or an earlier one; or it goes with another's fix, and is triaged
            // again where that ends without one.
            AskCourse or IgnoreCourse or FlowQuestions.Plan or "duplicate" or JoinCourse => false,
            var course => throw new InvalidOperationException($"'{root.Spelling}' ended with the course '{course}', of which nothing says what it settles."),
        };
    }

    /// <summary>Whether <paramref name="triage"/> ended with its issue listed or sent to the next round, which no person decided.</summary>
    private static bool OnlyListed(FlowInstance triage) => triage.State == FlowInstanceState.Done && CourseOf(triage) is "list" or "next";

    /// <summary>
    /// The issue <paramref name="named"/> repeats or joins that has to be fixed for it, for <paramref name="named"/>'s own
    /// stops a step or is critical (<see cref="Urgent(FlowInstance)"/>) and nothing else has it fixed
    /// (<see cref="NeedsAFix"/>): the triage its chain of repeats and joins ends at, wherever a repeat of a join, or of one
    /// triaged again on its own, leads. Null where there is none, and for one owed a triage of its own again
    /// (<see cref="OwesATriageOfItsOwn"/>), a join and a repeat alike: that triage reads what stands itself. The one owner of what an urgent repeat needs of the issue it
    /// names: a fix, never the decision alone that settles any other. And one that answered <c>fix</c> of an issue only listed, or put
    /// off, has it fixed though nothing is urgent, where nothing else stands for the issue (<see cref="StandsBeside"/>): a fix that holds,
    /// what a person decided and what they are asked each do.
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
        return taken is not null && NeedsAFix(taken) && (!joins || IsAsked(taken) || IsWorkaround(taken))
            && (urgent || (OnlyListed(taken) && StandsBeside(taken) is null or { By: Holding.Listed }))
                ? taken
                : null;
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

    /// <summary>How a triage holds an issue, what stands for the issue first where more hold it (<see cref="StandsBeside"/>). An issue that stops a step, or is critical, is fixed whatever stands (<see cref="ToFixFor"/>).</summary>
    private enum Holding
    {
        /// <summary>It is being fixed by its solution, or was: by its own fix, or the one it joined (<see cref="FixOfIts"/>).</summary>
        Fix,

        /// <summary>A person decided on it, here or in an earlier run, and nothing has it fixed by its solution.</summary>
        Decided,

        /// <summary>A person is asked of it.</summary>
        Asked,

        /// <summary>It joined one that is not decided yet: it holds nothing for another till that one is, save for one that is urgent, for which that one is fixed.</summary>
        Waits,

        /// <summary>A triage alone listed it, or put it off.</summary>
        Listed,

        /// <summary>Its fix was given up: it holds nothing for another.</summary>
        GivenUp,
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

        /// <summary>
        /// What stands for <paramref name="issue"/>, and how: the table (<see cref="StandsBeside"/>), which alone reads which triages
        /// hold it in each way - no one outside can.
        /// </summary>
        /// <param name="issue">An issue, by its title at its place.</param>
        /// <param name="another">Whether a triage that holds it is another than the one asked for.</param>
        /// <param name="holds">Whether a fix holds for the one asked for.</param>
        /// <param name="fixes">Whether a fix stands for it at all.</param>
        /// <param name="urgent">Whether that one stops a step or is critical.</param>
        public (FlowInstance Held, Holding By)? Beside((string Title, string Where) issue, Func<FlowInstance, bool> another, Func<FlowInstance, bool> holds, bool fixes, bool urgent)
            // Of the fixes the one first done last, or at work: where that was done before the report's attempt began, so was every other.
            => fixes && Of(issue, Holding.Fix).FirstOrDefault(another) is { } fix && holds(fix) ? (fix, Holding.Fix)
                : Of(issue, Holding.Decided).FirstOrDefault(another) is { } decided ? (decided, Holding.Decided)
                : Of(issue, Holding.Asked).LastOrDefault(another) is { } asked ? (asked, Holding.Asked)
                : urgent && Of(issue, Holding.Waits).FirstOrDefault(another) is { } waits ? (waits, Holding.Waits)
                : Of(issue, Holding.Listed).FirstOrDefault(another) is { } listed ? (listed, Holding.Listed)
                : null;

        /// <summary>The triages of <paramref name="issue"/> that may come to follow another: each a person is asked of, then each that is only listed.</summary>
        public IReadOnlyList<FlowInstance> MayFollow((string Title, string Where) issue) => [.. Of(issue, Holding.Asked), .. Of(issue, Holding.Listed)];

        /// <summary>
        /// The triage that <paramref name="issue"/> was decided on by, and what overrules it: of the triages that have the issue fixed and
        /// to which a repeat or join of it leads that stops a step or is critical, the one whose fix was first done last, or is at work,
        /// with the first such repeat. Null where nothing does.
        /// </summary>
        /// <param name="issue">An issue, by its title at its place.</param>
        /// <param name="another">Whether the one decided on is another than the one that has it fixed.</param>
        public (FlowInstance Urgent, FlowInstance Leads, FlowInstance Decided)? OverruledBy((string Title, string Where) issue, Func<FlowInstance, FlowInstance, bool> another)
        {
            Work.Step();
            return _of.TryGetValue(issue, out var kept) && kept.UrgentlyFixed is var (urgent, leads) && Of(issue, Holding.Decided).FirstOrDefault(held => another(held, leads)) is { } decided
                ? (urgent, leads, decided)
                : null;
        }

        /// <summary>The triages that hold <paramref name="issue"/> as <paramref name="by"/> says: the one whose fix was first done last, or is at work, first, then the newest.</summary>
        private IEnumerable<FlowInstance> Of((string Title, string Where) issue, Holding by) => _of.TryGetValue(issue, out var kept) ? kept.Of(by) : [];

        /// <summary>The issues whose holders may have turned since this was last asked, each once, by one title of it.</summary>
        public IReadOnlyList<(string Title, string Where)> TakeTurned()
        {
            var turned = _turned;
            _turned = [];
            return [.. turned.DistinctBy(StandingOf)];
        }

        /// <summary>Every title of <paramref name="issue"/>, in one order.</summary>
        public string TitlesOf((string Title, string Where) issue)
            => string.Join(", ", (_of.TryGetValue(issue, out var kept) ? kept.Titles : [issue]).Select(title => $"{title.Title} ({title.Where})").Order(StringComparer.Ordinal));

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
                kept.Leave(triage, was);
            }

            if (held is not null)
            {
                // However it was read to hold before, through another of its triages: it holds one way at a time.
                _by[triage] = held;
                kept.Lead(new(held, by, firstFixedIn), urgent ? triage : null);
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
        private readonly SortedSet<Held>[] _of = [.. Enum.GetValues<Holding>().Select(_ => new SortedSet<Held>(InOrder))];

        /// <summary>For each triage that holds the issue: how it does, how many of the issue's triages lead there, and those of them that name another's and stop a step or are critical, by when the run made each.</summary>
        private readonly Dictionary<FlowInstance, (Held Held, int Leading, SortedSet<FlowInstance> Urgent)> _holds = new(ReferenceEqualityComparer.Instance);

        /// <summary>Of those that have it fixed, the ones such an urgent one leads to, in the same order.</summary>
        private readonly SortedSet<Held> _urgentlyFixed = new(InOrder);

        /// <summary>Every title of the issue, at its place.</summary>
        public List<(string Title, string Where)> Titles { get; } = [issue];

        private static Comparer<Held> InOrder { get; } = Comparer<Held>.Create((one, other) => (one.FirstFixedIn, one.Triage.MadeAt).CompareTo((other.FirstFixedIn, other.Triage.MadeAt)));

        /// <summary>How many titles and triages are kept.</summary>
        public int Size { get; private set; } = 1;

        /// <summary>Of those that have it fixed and that an urgent one leads to, the one whose fix was first done last, or is at work, with the first such; null for none.</summary>
        public (FlowInstance Urgent, FlowInstance Leads)? UrgentlyFixed
            => _urgentlyFixed.Count > 0 && _urgentlyFixed.Max is { Triage: { } leads } ? (_holds[leads].Urgent.Min!, leads) : null;

        public IEnumerable<FlowInstance> Of(Holding by)
        {
            foreach (var held in _of[(int)by].Reverse())
            {
                Work.Step();
                yield return held.Triage;
            }
        }

        /// <summary>One more of the issue's triages leads to <paramref name="held"/>, which holds it as given; that triage itself where it names another's and stops a step or is critical.</summary>
        public void Lead(Held held, FlowInstance? urgent)
        {
            var (_, leading, urgents) = Taken(held.Triage);
            Size++;

            if (urgent is not null)
            {
                _ = urgents.Add(urgent);
            }

            Hold(held, leading + 1, urgents);
        }

        /// <summary><paramref name="triage"/>, one of the issue's, leads to <paramref name="held"/> no more.</summary>
        public void Leave(FlowInstance triage, FlowInstance held)
        {
            var (before, leading, urgents) = Taken(held);
            Size--;
            _ = urgents.Remove(triage);
            Hold(before!.Value, leading - 1, urgents);
        }

        /// <summary>Takes over what is kept of <paramref name="other"/>, which is the same issue.</summary>
        public void TakeOver(OneIssue other)
        {
            Titles.AddRange(other.Titles);
            Size += other.Size;

            foreach (var (held, leading, urgents) in Work.Each(other._holds.Values))
            {
                var (_, before, own) = Taken(held.Triage);
                own.UnionWith(Work.Each(urgents));
                Hold(held, before + leading, own);
            }
        }

        /// <summary>What is kept of <paramref name="triage"/> as one that holds the issue, taken out; none of it where it holds none.</summary>
        private (Held? Held, int Leading, SortedSet<FlowInstance> Urgent) Taken(FlowInstance triage)
        {
            if (!_holds.Remove(triage, out var kept))
            {
                return (null, 0, new(Comparer<FlowInstance>.Create((one, other) => one.MadeAt.CompareTo(other.MadeAt))));
            }

            _ = _of[(int)kept.Held.By].Remove(kept.Held);
            _ = _urgentlyFixed.Remove(kept.Held);
            return kept;
        }

        private void Hold(Held held, int leading, SortedSet<FlowInstance> urgent)
        {
            if (leading == 0)
            {
                return;
            }

            _holds[held.Triage] = (held, leading, urgent);
            _ = _of[(int)held.By].Add(held);

            if (held.By == Holding.Fix && urgent.Count > 0)
            {
                _ = _urgentlyFixed.Add(held);
            }
        }
    }
}
